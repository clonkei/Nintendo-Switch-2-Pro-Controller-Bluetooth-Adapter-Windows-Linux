import argparse
import asyncio
import sys
from contextlib import AsyncExitStack
from pathlib import Path

from button_output import ButtonOutput, NEUTRAL_REPORT
from console_session import choose_language, run_with_reset
from localization import APPLICATION_NAME, restart_message, set_language, text
from nintendo_protocol import advertised_host, parse_report, register, command_packet
from preferences import clear_preferences, load_language, save_language


INITIALIZE = "00c5af5d-1964-4e30-8f51-1956f96bd282"
INPUT = "ab7de9be-89fe-49ad-828f-118f09df7fd2"
COMMAND = "649d4ac9-8eb7-4e6c-af44-1ea54fe5f005"
RESPONSE = "c765a961-d9d8-4d36-a20a-5315b111836a"
TIMEOUT = 12
CONNECT_TIMEOUT = 30
INPUT_SILENCE = 1
RECONNECT_DELAY = 2


async def local_address(adapter):
    """Ask BlueZ for the address of the selected adapter and check that it is powered on."""
    from dbus_fast import BusType, Message, MessageType
    from dbus_fast.aio import MessageBus

    async with asyncio.timeout(TIMEOUT):
        bus = await MessageBus(bus_type=BusType.SYSTEM).connect()
        try:
            response = await bus.call(Message(
                destination="org.bluez",
                path=f"/org/bluez/{adapter}",
                interface="org.freedesktop.DBus.Properties",
                member="GetAll",
                signature="s",
                body=["org.bluez.Adapter1"],
            ))
        finally:
            bus.disconnect()

    if response.message_type != MessageType.METHOD_RETURN or not response.body[0]:
        raise OSError(text(f"BlueZ cannot find adapter {adapter}. Check that Bluetooth is available.",
                           f"BlueZ no encuentra el adaptador {adapter}. Comprueba que Bluetooth esté disponible."))
    properties = response.body[0]
    if not properties["Powered"].value:
        raise OSError(text(f"Turn on Bluetooth adapter {adapter} before continuing.",
                           f"Activa el adaptador Bluetooth {adapter} antes de continuar."))
    return int(properties["Address"].value.replace(":", ""), 16)


async def find_controller(adapter, address):
    """Scan for an unpaired controller or one already registered to this adapter."""
    from bleak import BleakScanner

    found = asyncio.get_running_loop().create_future()
    registered_elsewhere = False

    def detect(device, advertisement):
        nonlocal registered_elsewhere
        host = advertised_host(advertisement.manufacturer_data.get(0x0553, b""))
        if host is not None and host not in (0, address):
            registered_elsewhere = True
        if not found.done() and host in (0, address):
            found.set_result((device, host == 0))

    try:
        async with asyncio.timeout(45):
            async with BleakScanner(detect, bluez={"adapter": adapter}):
                return await found
    except TimeoutError as error:
        if registered_elsewhere:
            raise TimeoutError(text(
                f"A controller registered to another adapter was detected. Hold SYNC to register it with {adapter}.",
                f"Se detectó un mando vinculado a otro adaptador. Mantén pulsado SYNC para vincularlo con {adapter}.",
            )) from error
        raise TimeoutError(text(
            f"No compatible controller was found on {adapter}. Move it closer and hold SYNC until the lights flash.",
            f"No se encontró un mando compatible en {adapter}. Acércalo y mantén pulsado SYNC hasta que parpadeen las luces.",
        )) from error


async def prefer_le(device):
    """Select LE on BlueZ devices that expose a choice of transport."""
    from dbus_fast import BusType, Message, MessageType, Variant
    from dbus_fast.aio import MessageBus

    details = device.details
    bearer = details["props"].get("PreferredBearer")
    if bearer is None or bearer == "le":
        return

    async with asyncio.timeout(TIMEOUT):
        bus = await MessageBus(bus_type=BusType.SYSTEM).connect()
        try:
            response = await bus.call(Message(
                destination="org.bluez",
                path=details["path"],
                interface="org.freedesktop.DBus.Properties",
                member="Set",
                signature="ssv",
                body=["org.bluez.Device1", "PreferredBearer", Variant("s", "le")],
            ))
        finally:
            bus.disconnect()

    if response.message_type == MessageType.ERROR:
        detail = response.body[0] if response.body else response.error_name
        print(text(f"BlueZ could not select Bluetooth LE ({detail}).",
                   f"BlueZ no pudo seleccionar Bluetooth LE ({detail})."), file=sys.stderr)


async def relay(device, address, pair, controller, rumble):
    """Open one Bluetooth session, initialize the pad and relay input and vibration."""
    from bleak import BleakClient
    from bleak.exc import BleakError
    from virtual_controller import MAPPED_BUTTONS

    loop = asyncio.get_running_loop()
    completed = loop.create_future()
    input_changed = asyncio.Event()
    active = False
    last_report = None
    pending = None

    def submit(report):
        # Timer callbacks use the same error path as Bluetooth notifications.
        if completed.done():
            return
        try:
            controller.send(report)
        except OSError as error:
            completed.set_result(error)
            input_changed.set()

    output = ButtonOutput(submit, loop, MAPPED_BUTTONS)

    def disconnected(_client):
        if not completed.done():
            completed.set_result(None)
        if pending is not None and not pending[2].done():
            pending[2].set_exception(BleakError("Bluetooth disconnected while waiting for a response"))
        output.close()
        input_changed.set()

    def receive_input(_characteristic, data):
        """Forward complete gameplay reports once setup has finished."""
        nonlocal last_report
        if not active or completed.done() or len(data) < 16:
            return
        last_report = loop.time()
        output.receive(parse_report(data))
        input_changed.set()

    print(text("Controller detected. Opening the Bluetooth link.",
               "Mando detectado. Abriendo el enlace Bluetooth."), flush=True)
    await prefer_le(device)
    async with AsyncExitStack() as connection:
        try:
            client = await connection.enter_async_context(
                BleakClient(device, timeout=CONNECT_TIMEOUT, disconnected_callback=disconnected)
            )
        except TimeoutError as error:
            raise TimeoutError(text(
                f"BlueZ did not complete the Bluetooth connection and GATT discovery within {CONNECT_TIMEOUT} seconds.",
                f"BlueZ no completó la conexión Bluetooth y la detección de servicios GATT en {CONNECT_TIMEOUT} segundos.",
            )) from error
        print(text("Bluetooth link open. Initializing the controller.",
                   "Enlace Bluetooth abierto. Inicializando el mando."), flush=True)
        def receive_response(_characteristic, data):
            if pending is None or len(data) < 8:
                return
            code, step, response = pending
            if not response.done() and data[0] == code and data[3] == step:
                response.set_result(data[8:])

        async def write(uuid, data):
            characteristic = client.services.get_characteristic(uuid)
            if characteristic is None:
                raise OSError(text("The controller does not expose the expected Bluetooth service.", "El mando no ofrece el servicio Bluetooth esperado."))
            await client.write_gatt_char(
                characteristic, data, response="write-without-response" not in characteristic.properties
            )

        async def send(code, step, upload):
            """Wait for a response matching the command and step currently in progress."""
            nonlocal pending
            response = loop.create_future()
            pending = code, step, response
            try:
                async with asyncio.timeout(TIMEOUT):
                    await write(COMMAND, command_packet(code, step, upload))
                    return await response
            except TimeoutError as error:
                raise TimeoutError(text("The controller did not respond.", "El mando no respondió.")) from error
            finally:
                pending = None

        async with asyncio.timeout(TIMEOUT):
            await client.start_notify(RESPONSE, receive_response)
            await client.start_notify(INPUT, receive_input)
            await write(INITIALIZE, b"\x01\x00")
        if pair:
            print(text("Registering the controller with this adapter.",
                       "Vinculando el mando con este adaptador."), flush=True)
            await register(address, send)
        await send(0x0C, 2, b"\x03\x00\x00\x00")
        await send(0x0C, 4, b"\x03\x00\x00\x00")

        # A failed player light command can be ignored once Bluetooth is ready.
        try:
            async with asyncio.timeout(1):
                await write(COMMAND, command_packet(0x09, 0x07, b"\x01" + bytes(7)))
        except (BleakError, OSError):
            print(text("Could not set the controller's player light.", "No se pudo fijar la luz de jugador del mando."), file=sys.stderr)

        async with rumble.relay(client):
            print(text("Waiting for the first input report. Press a button on the controller.",
                       "Esperando el primer informe de entrada. Pulsa un botón del mando."), flush=True)
            active = True
            try:
                try:
                    async with asyncio.timeout(TIMEOUT):
                        await input_changed.wait()
                except TimeoutError as error:
                    raise TimeoutError(text(
                        "The Bluetooth link opened, but the controller sent no valid input reports.",
                        "Se abrió el enlace Bluetooth, pero no se recibieron informes de entrada válidos.",
                    )) from error
                if not completed.done():
                    print(text("Controller connected. Open Steam → Settings → Controller.", "Mando conectado. Abre Steam → Parámetros → Mando."), flush=True)

                released_after = None
                while not completed.done():
                    input_changed.clear()
                    elapsed = loop.time() - last_report
                    if elapsed >= TIMEOUT:
                        return
                    if elapsed >= INPUT_SILENCE and released_after != last_report:
                        output.close()
                        submit(NEUTRAL_REPORT)
                        output = ButtonOutput(submit, loop, MAPPED_BUTTONS)
                        released_after = last_report
                    if completed.done():
                        break
                    deadline = TIMEOUT if released_after == last_report else INPUT_SILENCE
                    try:
                        async with asyncio.timeout(deadline - elapsed):
                            await input_changed.wait()
                    except TimeoutError:
                        pass
            finally:
                active = False
                output.close()

        error = completed.result()
        if error is not None:
            raise error


async def run(adapter):
    """Keep the same virtual device across Bluetooth reconnects."""
    from bleak.exc import BleakError
    from virtual_controller import VirtualController, open_controller
    from rumble import Rumble

    try:
        address = await local_address(adapter)
        with open_controller() as virtual_device, Rumble(virtual_device) as rumble:
            print(text(f"Scanning on {adapter}. Unplug the controller. Press HOME if already paired, or hold SYNC.",
                       f"Buscando en {adapter}. Desenchufa el mando. Pulsa HOME si ya está vinculado o mantén pulsado SYNC."), flush=True)
            controller = VirtualController(virtual_device)
            device, pair = await find_controller(adapter, address)
            while True:
                try:
                    await relay(device, address, pair, controller, rumble)
                except (BleakError, TimeoutError) as error:
                    detail = str(error) or type(error).__name__
                    print(text(f"Bluetooth connection interrupted ({detail}).", f"Conexión Bluetooth interrumpida ({detail})."), file=sys.stderr)
                finally:
                    controller.send(NEUTRAL_REPORT)
                    for effect_id in list(rumble.playback):
                        rumble.stop(effect_id)
                print(text("Reconnecting. Press HOME if needed.", "Reconectando. Pulsa HOME si hace falta."), flush=True)
                while True:
                    await asyncio.sleep(RECONNECT_DELAY)
                    try:
                        device, pair = await find_controller(adapter, address)
                        break
                    except TimeoutError as error:
                        print(error, file=sys.stderr)
    except BleakError as error:
        raise OSError(text(f"Bluetooth error: {error}", f"Error de Bluetooth: {error}")) from error


def main():
    """Handle version display and turn command-line failures into exit codes."""
    version = Path(__file__).resolve().parents[1].joinpath("VERSION").read_text(encoding="utf-8").strip()
    title = f"{APPLICATION_NAME} {version}"
    if "--version" in sys.argv[1:]:
        print(title)
        return 0
    try:
        return start(title)
    except KeyboardInterrupt:
        return 0
    except OSError as error:
        print(f"{APPLICATION_NAME}: {error}", file=sys.stderr)
        return 1


def start(title):
    """Read launch options and preferences, then enter the asyncio event loop."""
    language = load_language()
    set_language(language)
    parser = argparse.ArgumentParser(description=text("Use the Switch 2 Pro Controller in Steam for Linux.", "Usa el Switch 2 Pro Controller en Steam para Linux."))
    parser.add_argument("--version", action="version", version=title)
    parser.add_argument("--adapter", "--adaptador", default="hci0", help=text("BlueZ adapter, defaults to hci0", "adaptador BlueZ, por defecto hci0"))
    args = parser.parse_args()
    if sys.platform != "linux":
        parser.error(text(f"This version requires Linux. On Windows 11, open {APPLICATION_NAME}.exe.",
                          f"Esta versión requiere Linux. En Windows 11 abre {APPLICATION_NAME}.exe."))

    print(title, flush=True)
    if language is None and sys.stdin.isatty():
        language = choose_language()
        if language is None:
            return 0
        set_language(language)
        save_language(language)

    if not args.adapter.startswith("hci") or not args.adapter[3:].isascii() or not args.adapter[3:].isdigit():
        parser.error(text("Specify an adapter such as hci0 or hci1.", "Indica un adaptador como hci0 o hci1."))

    try:
        print(text("Selected virtual controller mode: Xbox 360.", "Perfil de mando virtual seleccionado: Xbox 360."), flush=True)
        print(text("Ctrl+C to quit. Ctrl+R to clear preferences and quit.",
                   "Ctrl+C para salir. Ctrl+R para borrar las preferencias y salir."), flush=True)
        reset = asyncio.run(run_with_reset(lambda: run(args.adapter)))
        if reset:
            clear_preferences()
            print(restart_message())
        return 0
    except ModuleNotFoundError as error:
        print(text(f"Missing dependency ({error.name}). Install Linux/requirements.txt.",
                   f"Falta una dependencia ({error.name}). Instala Linux/requirements.txt."), file=sys.stderr)
    except TimeoutError as error:
        print(str(error) or text("The Bluetooth connection timed out.", "La conexión Bluetooth agotó el tiempo de espera."), file=sys.stderr)
    return 1

if __name__ == "__main__":
    sys.exit(main())
