import hmac
import secrets
import struct

from localization import text


def advertised_host(data):
    """Read the registered Bluetooth adapter from a compatible controller advertisement."""
    if len(data) < 16 or data[3:7] != b"\x7e\x05\x69\x20":
        return None
    return int.from_bytes(data[10:16], "little")


def command_packet(command, step, payload):
    """Build a Nintendo command with its header and payload."""
    return bytes((command, 0x91, 1, step, 0, len(payload), 0, 0)) + payload


def parse_report(data):
    """Unpack the button mask and four 12-bit stick coordinates from a report."""
    buttons = struct.unpack_from("<I", data, 4)[0]
    left = int.from_bytes(data[10:13], "little")
    right = int.from_bytes(data[13:16], "little")
    return buttons, left & 4095, left >> 12, right & 4095, right >> 12


def validate(response, length):
    if len(response) < length or response[0] != 1:
        raise OSError(text("The controller rejected pairing. Press SYNC again.", "El mando rechazó la sincronización. Vuelve a pulsar SYNC."))
    return response


async def register(address, send):
    """Register the local adapter and verify the controller's pairing challenge."""
    from cryptography.hazmat.primitives.ciphers import Cipher, algorithms, modes

    register_command = 0x15
    address_bytes = address.to_bytes(6, "little")
    validate(await send(register_command, 1, b"\x00\x02" + address_bytes * 2), 9)
    fragment = secrets.token_bytes(16)
    response = validate(await send(register_command, 4, b"\x00" + fragment), 17)
    challenge = secrets.token_bytes(16)
    confirmation = validate(await send(register_command, 2, b"\x00" + challenge), 17)
    key = bytes(a ^ b for a, b in zip(fragment, response[1:17]))[::-1]
    encryptor = Cipher(algorithms.AES(key), modes.ECB()).encryptor()
    expected = encryptor.update(challenge[::-1]) + encryptor.finalize()
    if not hmac.compare_digest(expected, confirmation[1:17]):
        raise OSError(text("The controller did not confirm pairing.", "El mando no confirmó la sincronización."))
    validate(await send(register_command, 3, b"\x00"), 1)
