import argparse
import asyncio
import sys
from pathlib import Path
from protocolo_nintendo import anfitrion_anunciado, interpretar, registrar, trama


INICIO = "00c5af5d-1964-4e30-8f51-1956f96bd282"
ENTRADA = "ab7de9be-89fe-49ad-828f-118f09df7fd2"
COMANDO = "649d4ac9-8eb7-4e6c-af44-1ea54fe5f005"
RESPUESTA = "c765a961-d9d8-4d36-a20a-5315b111836a"
TIEMPO = 12


async def direccion_local(adaptador):
    from dbus_fast import BusType, Message, MessageType
    from dbus_fast.aio import MessageBus

    async with asyncio.timeout(TIEMPO):
        bus = await MessageBus(bus_type=BusType.SYSTEM).connect()
        try:
            respuesta = await bus.call(Message(
                destination="org.bluez",
                path=f"/org/bluez/{adaptador}",
                interface="org.freedesktop.DBus.Properties",
                member="GetAll",
                signature="s",
                body=["org.bluez.Adapter1"],
            ))
        finally:
            bus.disconnect()

    if respuesta.message_type != MessageType.METHOD_RETURN or not respuesta.body[0]:
        raise OSError(f"BlueZ no encuentra el adaptador {adaptador}. Comprueba que Bluetooth esté disponible.")
    propiedades = respuesta.body[0]
    if not propiedades["Powered"].value:
        raise OSError(f"Activa el adaptador Bluetooth {adaptador} antes de continuar.")
    return int(propiedades["Address"].value.replace(":", ""), 16)


async def buscar(adaptador, direccion):
    from bleak import BleakScanner

    encontrado = asyncio.get_running_loop().create_future()

    def detectar(dispositivo, anuncio):
        anfitrion = anfitrion_anunciado(anuncio.manufacturer_data.get(0x0553, b""))
        if not encontrado.done() and anfitrion in (0, direccion):
            encontrado.set_result((dispositivo, anfitrion == 0))

    try:
        async with asyncio.timeout(45):
            async with BleakScanner(detectar, bluez={"adapter": adaptador}):
                return await encontrado
    except TimeoutError as error:
        raise OSError("No se encontró el mando. Acércalo al PC y mantén pulsado SYNC.") from error


async def transmitir(dispositivo, direccion, sincronizar, mando, vibracion):
    from bleak import BleakClient
    from bleak.exc import BleakError

    bucle = asyncio.get_running_loop()
    fin = bucle.create_future()
    primera_lectura = asyncio.Event()
    activo = False
    ultima_lectura = 0.0

    def desconectado(_cliente):
        if not fin.done():
            fin.set_result(None)
        primera_lectura.set()

    def recibir_entrada(_caracteristica, datos):
        nonlocal ultima_lectura
        if not activo or fin.done() or len(datos) < 16:
            return
        try:
            mando.enviar(interpretar(datos))
        except OSError as error:
            fin.set_result(error)
        ultima_lectura = bucle.time()
        primera_lectura.set()

    async with BleakClient(dispositivo, timeout=TIEMPO, disconnected_callback=desconectado) as cliente:
        pendiente = None

        def recibir_respuesta(_caracteristica, datos):
            if pendiente is None or len(datos) < 8:
                return
            codigo, paso, respuesta = pendiente
            if not respuesta.done() and datos[0] == codigo and datos[3] == paso:
                respuesta.set_result(datos[8:])

        async def escribir(uuid, datos):
            caracteristica = cliente.services.get_characteristic(uuid)
            if caracteristica is None:
                raise OSError("El mando no ofrece el servicio Bluetooth esperado.")
            await cliente.write_gatt_char(
                caracteristica, datos, response="write-without-response" not in caracteristica.properties
            )

        async def enviar(codigo, paso, carga):
            nonlocal pendiente
            respuesta = bucle.create_future()
            pendiente = codigo, paso, respuesta
            try:
                async with asyncio.timeout(TIEMPO):
                    await escribir(COMANDO, trama(codigo, paso, carga))
                    return await respuesta
            except TimeoutError as error:
                raise OSError("El mando no respondió. Vuelve a abrir el programa y pulsa SYNC.") from error
            finally:
                pendiente = None

        async with asyncio.timeout(TIEMPO):
            await cliente.start_notify(RESPUESTA, recibir_respuesta)
            await cliente.start_notify(ENTRADA, recibir_entrada)
            await escribir(INICIO, b"\x01\x00")
        if sincronizar:
            await registrar(direccion, enviar)
        await enviar(0x0C, 2, b"\x03\x00\x00\x00")
        await enviar(0x0C, 4, b"\x03\x00\x00\x00")

        # Patrón fijo de jugador 1, independiente de la recepción de entradas.
        try:
            async with asyncio.timeout(1):
                await escribir(COMANDO, trama(0x09, 0x07, b"\x01" + bytes(7)))
        except (BleakError, OSError):
            print("No se pudo fijar la luz de jugador del mando.", file=sys.stderr)

        async with vibracion.transmitir(cliente):
            activo = True
            async with asyncio.timeout(TIEMPO):
                await primera_lectura.wait()
            if not fin.done():
                print("Mando conectado. Abre Steam → Parámetros → Mando.", flush=True)

            while not fin.done():
                transcurrido = bucle.time() - ultima_lectura
                if transcurrido >= TIEMPO:
                    raise OSError("La conexión Bluetooth dejó de enviar datos.")
                await asyncio.wait((fin,), timeout=TIEMPO - transcurrido)

        error = fin.result()
        if error is not None:
            raise error


async def ejecutar(adaptador):
    from mando_virtual import MandoVirtual, abrir
    from vibracion import Vibracion

    direccion = await direccion_local(adaptador)
    with abrir() as dispositivo_virtual, Vibracion(dispositivo_virtual) as vibracion:
        print("Desenchufa el mando. Pulsa HOME si ya está vinculado o mantén pulsado SYNC.", flush=True)
        dispositivo, sincronizar = await buscar(adaptador, direccion)
        await transmitir(dispositivo, direccion, sincronizar, MandoVirtual(dispositivo_virtual), vibracion)
    print("El mando se ha desconectado.")


def main():
    version = Path(__file__).resolve().parents[1].joinpath("VERSION").read_text(encoding="utf-8").strip()
    nombre = f"Mando Directo {version}"
    parser = argparse.ArgumentParser(description="Usa el Switch 2 Pro Controller en Steam para Linux.")
    parser.add_argument("--version", action="version", version=nombre)
    parser.add_argument("--adaptador", default="hci0", help="adaptador BlueZ, por defecto hci0")
    args = parser.parse_args()
    if sys.platform != "linux":
        parser.error("Esta versión requiere Linux. En Windows 11 abre Programa/MandoDirecto.exe.")
    if not args.adaptador.startswith("hci") or not args.adaptador[3:].isascii() or not args.adaptador[3:].isdigit():
        parser.error("Indica un adaptador como hci0 o hci1.")

    print(nombre, flush=True)
    try:
        from bleak.exc import BleakError
    except ModuleNotFoundError as error:
        print(f"Falta una dependencia ({error.name}). Instala Linux/requirements.txt.", file=sys.stderr)
        return 1

    try:
        asyncio.run(ejecutar(args.adaptador))
    except KeyboardInterrupt:
        return 0
    except TimeoutError:
        print("La conexión Bluetooth agotó el tiempo de espera.", file=sys.stderr)
        return 1
    except (BleakError, OSError) as error:
        print(f"Mando Directo: {error}", file=sys.stderr)
        return 1
    except ModuleNotFoundError as error:
        print(f"Falta una dependencia ({error.name}). Instala Linux/requirements.txt.", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
