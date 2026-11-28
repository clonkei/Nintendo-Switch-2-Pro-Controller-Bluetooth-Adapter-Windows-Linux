from evdev import AbsInfo, UInput, ecodes as e
from evdev.uinput import UInputError


# Como en Windows, los botones se asignan por su posición física.
BOTONES = (
    (2, e.BTN_SOUTH), (3, e.BTN_EAST), (0, e.BTN_WEST), (1, e.BTN_NORTH),
    (11, e.BTN_TL), (10, e.BTN_TR), (8, e.BTN_START), (9, e.BTN_SELECT),
    (22, e.BTN_MODE), (6, e.BTN_THUMBL), (12, e.BTN_THUMBR),
)
PALANCAS = (e.ABS_X, e.ABS_Y, e.ABS_RX, e.ABS_RY)
GATILLOS = (e.ABS_Z, e.ABS_RZ)
CRUCETA = (e.ABS_HAT0X, e.ABS_HAT0Y)
EJES = PALANCAS + GATILLOS + CRUCETA


def eje(valor):
    desplazamiento = valor - 2048
    magnitud = max(0, abs(desplazamiento) - 120)
    alcance = 1928 if desplazamiento < 0 else 1927
    escalado = magnitud * 32767 // alcance
    return -escalado if desplazamiento < 0 else escalado


def abrir():
    capacidades = {
        e.EV_KEY: [codigo for _, codigo in BOTONES],
        e.EV_FF: [e.FF_RUMBLE],
        e.EV_ABS: [
            *((codigo, AbsInfo(0, -32767, 32767, 0, 0, 0)) for codigo in PALANCAS),
            *((codigo, AbsInfo(0, 0, 255, 0, 0, 0)) for codigo in GATILLOS),
            *((codigo, AbsInfo(0, -1, 1, 0, 0, 0)) for codigo in CRUCETA),
        ],
    }
    try:
        # Identidad y ejes de Xbox 360 para los perfiles SDL y Steam Input.
        return UInput(capacidades, name="Mando Directo Xbox 360", bustype=e.BUS_USB,
                      vendor=0x045E, product=0x028E, version=0x0114)
    except (OSError, UInputError) as error:
        raise OSError(f"No se pudo abrir /dev/uinput. Revisa los permisos del manual ({error}).") from error


class MandoVirtual:
    def __init__(self, dispositivo):
        self.dispositivo = dispositivo
        self.botones = 0
        self.ejes = (0,) * len(EJES)

    def enviar(self, lectura):
        botones, ix, iy, dx, dy = lectura
        # Linux usa Y positiva hacia abajo en las palancas.
        ejes = (
            eje(ix), -eje(iy), eje(dx), -eje(dy),
            255 if botones & (1 << 23) else 0,
            255 if botones & (1 << 7) else 0,
            ((botones >> 18) & 1) - ((botones >> 19) & 1),
            ((botones >> 16) & 1) - ((botones >> 17) & 1),
        )
        cambios = self.botones ^ botones
        if cambios == 0 and ejes == self.ejes:
            return

        escritos = False
        for bit, codigo in BOTONES:
            if cambios & (1 << bit):
                self.dispositivo.write(e.EV_KEY, codigo, (botones >> bit) & 1)
                escritos = True
        for codigo, anterior, valor in zip(EJES, self.ejes, ejes):
            if anterior != valor:
                self.dispositivo.write(e.EV_ABS, codigo, valor)
                escritos = True
        if escritos:
            self.dispositivo.syn()
        self.botones = botones
        self.ejes = ejes
