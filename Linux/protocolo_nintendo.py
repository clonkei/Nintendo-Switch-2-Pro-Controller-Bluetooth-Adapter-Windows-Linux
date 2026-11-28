import hmac
import secrets
import struct


def anfitrion_anunciado(datos):
    if len(datos) < 16 or datos[3:7] != b"\x7e\x05\x69\x20":
        return None
    return int.from_bytes(datos[10:16], "little")


def trama(comando, paso, carga):
    return bytes((comando, 0x91, 1, paso, 0, len(carga), 0, 0)) + carga


def interpretar(datos):
    botones = struct.unpack_from("<I", datos, 4)[0]
    izquierda = int.from_bytes(datos[10:13], "little")
    derecha = int.from_bytes(datos[13:16], "little")
    return botones, izquierda & 4095, izquierda >> 12, derecha & 4095, derecha >> 12


def validar(respuesta, longitud):
    if len(respuesta) < longitud or respuesta[0] != 1:
        raise OSError("El mando rechazó la sincronización. Vuelve a pulsar SYNC.")
    return respuesta


async def registrar(direccion, enviar):
    from cryptography.hazmat.primitives.ciphers import Cipher, algorithms, modes

    registrar_mando = 0x15
    direccion_le = direccion.to_bytes(6, "little")
    validar(await enviar(registrar_mando, 1, b"\x00\x02" + direccion_le * 2), 9)
    fragmento = secrets.token_bytes(16)
    respuesta = validar(await enviar(registrar_mando, 4, b"\x00" + fragmento), 17)
    reto = secrets.token_bytes(16)
    confirmacion = validar(await enviar(registrar_mando, 2, b"\x00" + reto), 17)
    clave = bytes(a ^ b for a, b in zip(fragmento, respuesta[1:17]))[::-1]
    cifrador = Cipher(algorithms.AES(clave), modes.ECB()).encryptor()
    esperado = cifrador.update(reto[::-1]) + cifrador.finalize()
    if not hmac.compare_digest(esperado, confirmacion[1:17]):
        raise OSError("El mando no confirmó la sincronización.")
    validar(await enviar(registrar_mando, 3, b"\x00"), 1)
