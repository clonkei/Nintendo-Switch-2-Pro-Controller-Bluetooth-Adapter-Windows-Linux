from localization import text

import asyncio
import errno
import sys
from contextlib import asynccontextmanager, suppress

from bleak.exc import BleakError
from evdev import ecodes as e
from evdev.uinput import UInputError


RUMBLE_CHARACTERISTIC = "cc483f51-9258-427d-a939-630c31f72b05"


def rumble_packet(sequence, strong, weak):
    """Encode one vibration packet with two frequency bands and a rolling sequence number."""
    high = (weak * 450 + 32767) // 65535
    low = (strong * 450 + 32767) // 65535
    sample = 0x187 | (high << 10) | (0x112 << 20) | (low << 30)
    block = bytes((0x50 | (sequence & 15),)) + sample.to_bytes(5, "little") * 3
    return b"\x00" + block * 2


class Rumble:
    """Receive uinput force-feedback requests and send motor intensities to the physical controller."""
    def __init__(self, device):
        self.device = device
        self.loop = asyncio.get_running_loop()
        self.effects = {}
        self.playback = {}
        self.changed = asyncio.Event()

    def __enter__(self):
        self.loop.add_reader(self.device.fd, self.receive)
        return self

    def __exit__(self, *_):
        self.loop.remove_reader(self.device.fd)
        for effect_id in list(self.playback):
            self.stop(effect_id)

    def receive(self):
        """Handle effect uploads, removals and playback requests from Linux."""
        try:
            for event in self.device.read():
                if event.type == e.EV_UINPUT and event.code == e.UI_FF_UPLOAD:
                    upload = self.device.begin_upload(event.value)
                    upload.retval = -errno.EINVAL
                    try:
                        effect = upload.effect
                        if effect.type == e.FF_RUMBLE:
                            motors = effect.u.ff_rumble_effect
                            replay = effect.ff_replay
                            self.effects[effect.id] = (
                                motors.strong_magnitude, motors.weak_magnitude,
                                replay.delay / 1000, replay.length / 1000,
                            )
                            upload.retval = 0
                            self.changed.set()
                    finally:
                        self.device.end_upload(upload)
                elif event.type == e.EV_UINPUT and event.code == e.UI_FF_ERASE:
                    erase = self.device.begin_erase(event.value)
                    self.stop(erase.effect_id)
                    self.effects.pop(erase.effect_id, None)
                    erase.retval = 0
                    self.device.end_erase(erase)
                elif event.type == e.EV_FF and event.code in self.effects:
                    self.stop(event.code)
                    if event.value > 0:
                        self.play(event.code, event.value)
        except BlockingIOError:
            pass
        except (OSError, UInputError) as error:
            self.loop.remove_reader(self.device.fd)
            for effect_id in list(self.playback):
                self.stop(effect_id)
            print(text(f"Could not read vibration commands ({error}).",
                       f"No se pudieron leer las órdenes de vibración ({error})."), file=sys.stderr)

    def play(self, effect_id, repeats):
        """Schedule effect activation and, for timed effects, the end of playback."""
        _, _, delay, duration = self.effects[effect_id]
        start = self.loop.time() + delay
        activate = self.loop.call_at(start, self.changed.set)
        finish = self.loop.call_at(start + duration * repeats, self.stop, effect_id) if duration else None
        self.playback[effect_id] = start, activate, finish

    def stop(self, effect_id):
        playback = self.playback.pop(effect_id, None)
        if playback is not None:
            _, activate, finish = playback
            activate.cancel()
            if finish is not None:
                finish.cancel()
            self.changed.set()

    def intensity(self):
        """Combine overlapping effects by taking the highest intensity for each motor."""
        now = self.loop.time()
        strong = weak = 0
        for effect_id, (start, _, _) in self.playback.items():
            if start <= now:
                strong_intensity, weak_intensity, _, _ = self.effects[effect_id]
                strong = max(strong, strong_intensity)
                weak = max(weak, weak_intensity)
        return strong, weak

    @asynccontextmanager
    async def relay(self, client):
        """Run the sender only while the connection exposes a vibration endpoint."""
        characteristic = client.services.get_characteristic(RUMBLE_CHARACTERISTIC)
        if characteristic is None:
            yield
            return
        task = asyncio.create_task(self.send(client, characteristic))
        try:
            yield
        finally:
            task.cancel()
            with suppress(asyncio.CancelledError):
                await task

    async def send(self, client, characteristic):
        """Refresh active effects and clear the motors when playback ends."""
        sequence = 0
        rumbling = False

        async def write(strong, weak):
            nonlocal sequence
            async with asyncio.timeout(1):
                await client.write_gatt_char(
                    characteristic, rumble_packet(sequence, strong, weak), response=False
                )
            sequence += 1

        try:
            while True:
                self.changed.clear()
                strong, weak = self.intensity()
                active = bool(strong or weak)
                if active or rumbling:
                    rumbling |= active
                    await write(strong, weak)
                    rumbling = active
                if active:
                    await asyncio.sleep(0.015)
                else:
                    await self.changed.wait()
        except (BleakError, OSError) as error:
            print(text(f"Could not send vibration over Bluetooth ({error}).",
                       f"No se pudo enviar la vibración por Bluetooth ({error})."), file=sys.stderr)
        finally:
            if rumbling and client.is_connected:
                with suppress(BleakError, OSError):
                    await write(0, 0)
