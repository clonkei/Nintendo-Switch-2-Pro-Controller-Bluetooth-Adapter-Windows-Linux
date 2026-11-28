import asyncio
import errno
import sys
from contextlib import asynccontextmanager, suppress

from bleak.exc import BleakError
from evdev import ecodes as e
from evdev.uinput import UInputError


CARACTERISTICA = "cc483f51-9258-427d-a939-630c31f72b05"


def trama_vibracion(secuencia, fuerte, suave):
    alta = (suave * 450 + 32767) // 65535
    baja = (fuerte * 450 + 32767) // 65535
    muestra = 0x187 | (alta << 10) | (0x112 << 20) | (baja << 30)
    bloque = bytes((0x50 | (secuencia & 15),)) + muestra.to_bytes(5, "little") * 3
    return b"\x00" + bloque * 2


class Vibracion:
    def __init__(self, dispositivo):
        self.dispositivo = dispositivo
        self.bucle = asyncio.get_running_loop()
        self.efectos = {}
        self.reproduccion = {}
        self.cambio = asyncio.Event()

    def __enter__(self):
        self.bucle.add_reader(self.dispositivo.fd, self.recibir)
        return self

    def __exit__(self, *_):
        self.bucle.remove_reader(self.dispositivo.fd)
        for identificador in list(self.reproduccion):
            self.detener(identificador)

    def recibir(self):
        try:
            for evento in self.dispositivo.read():
                if evento.type == e.EV_UINPUT and evento.code == e.UI_FF_UPLOAD:
                    carga = self.dispositivo.begin_upload(evento.value)
                    efecto = carga.effect
                    if efecto.type == e.FF_RUMBLE:
                        pulsos = efecto.u.ff_rumble_effect
                        self.efectos[efecto.id] = (
                            pulsos.strong_magnitude, pulsos.weak_magnitude,
                            efecto.replay.delay / 1000, efecto.replay.length / 1000,
                        )
                        carga.retval = 0
                        self.cambio.set()
                    else:
                        carga.retval = -errno.EINVAL
                    self.dispositivo.end_upload(carga)
                elif evento.type == e.EV_UINPUT and evento.code == e.UI_FF_ERASE:
                    borrado = self.dispositivo.begin_erase(evento.value)
                    self.detener(borrado.effect_id)
                    self.efectos.pop(borrado.effect_id, None)
                    borrado.retval = 0
                    self.dispositivo.end_erase(borrado)
                elif evento.type == e.EV_FF and evento.code in self.efectos:
                    self.detener(evento.code)
                    if evento.value > 0:
                        self.reproducir(evento.code, evento.value)
        except BlockingIOError:
            pass
        except (OSError, UInputError) as error:
            self.bucle.remove_reader(self.dispositivo.fd)
            for identificador in list(self.reproduccion):
                self.detener(identificador)
            print(f"No se pudieron leer las órdenes de vibración ({error}).", file=sys.stderr)

    def reproducir(self, identificador, repeticiones):
        _, _, retraso, duracion = self.efectos[identificador]
        inicio = self.bucle.time() + retraso
        activar = self.bucle.call_at(inicio, self.cambio.set)
        parar = self.bucle.call_at(inicio + duracion * repeticiones, self.detener, identificador) if duracion else None
        self.reproduccion[identificador] = inicio, activar, parar

    def detener(self, identificador):
        reproduccion = self.reproduccion.pop(identificador, None)
        if reproduccion is not None:
            _, activar, parar = reproduccion
            activar.cancel()
            if parar is not None:
                parar.cancel()
            self.cambio.set()

    def intensidad(self):
        ahora = self.bucle.time()
        fuerte = suave = 0
        for identificador, (inicio, _, _) in self.reproduccion.items():
            if inicio <= ahora:
                intensidad_fuerte, intensidad_suave, _, _ = self.efectos[identificador]
                fuerte = max(fuerte, intensidad_fuerte)
                suave = max(suave, intensidad_suave)
        return fuerte, suave

    @asynccontextmanager
    async def transmitir(self, cliente):
        caracteristica = cliente.services.get_characteristic(CARACTERISTICA)
        if caracteristica is None:
            yield
            return
        tarea = asyncio.create_task(self.enviar(cliente, caracteristica))
        try:
            yield
        finally:
            tarea.cancel()
            with suppress(asyncio.CancelledError):
                await tarea

    async def enviar(self, cliente, caracteristica):
        secuencia = 0
        vibrando = False

        async def escribir(fuerte, suave):
            nonlocal secuencia
            async with asyncio.timeout(1):
                await cliente.write_gatt_char(
                    caracteristica, trama_vibracion(secuencia, fuerte, suave), response=False
                )
            secuencia += 1

        try:
            while True:
                self.cambio.clear()
                fuerte, suave = self.intensidad()
                activo = bool(fuerte or suave)
                if activo or vibrando:
                    vibrando |= activo
                    await escribir(fuerte, suave)
                    vibrando = activo
                if activo:
                    await asyncio.sleep(0.015)
                else:
                    await self.cambio.wait()
        except (BleakError, OSError) as error:
            print(f"No se pudo enviar la vibración por Bluetooth ({error}).", file=sys.stderr)
        finally:
            if vibrando and cliente.is_connected:
                with suppress(BleakError, OSError):
                    await escribir(0, 0)
