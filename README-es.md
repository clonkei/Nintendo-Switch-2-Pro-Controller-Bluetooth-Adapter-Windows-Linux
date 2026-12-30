# Nintendo Switch 2 Pro Controller Bluetooth Adapter Windows-Linux

[Read in English](README-en.md)

Elige las instrucciones para [Windows 11](#windows-11) o [Linux](#linux).

La consola muestra la versión de Nintendo Switch 2 Pro Controller Bluetooth Adapter Windows-Linux al arrancar. Para consultarla sin conectar el mando, añade `--version` al comando de inicio. El archivo `VERSION` contiene la versión común del proyecto.

Al completar la conexión Bluetooth, Nintendo Switch 2 Pro Controller Bluetooth Adapter Windows-Linux solicita que quede fija la luz del jugador 1.

En el primer inicio interactivo, elige **1. Español** o **2. English**. La elección se guarda para los siguientes arranques. Pulsa **Ctrl+R** con la consola activa para borrar las preferencias y cerrar. La consola te indicará que reinicies Nintendo Switch 2 Pro Controller Bluetooth Adapter Windows-Linux para volver a elegir.

## Windows 11

Esta versión conecta el Nintendo Switch 2 Pro Controller por Bluetooth. En la primera configuración, elige **1. Xbox 360 (ViGEmBus)** o **2. Nintendo Switch Pro (Vibepollo)**. Windows recuerda el perfil elegido. Puedes usar `--xbox` o `--nintendo` para seleccionar un perfil solo durante ese arranque.

### 1. Instala el controlador del modo que quieras usar

- **Xbox 360.** Abre la [página oficial de ViGEmBus 1.22.0](https://github.com/nefarius/ViGEmBus/releases/tag/v1.22.0). En **Assets**, descarga **ViGEmBus_1.22.0_x64_x86_arm64.exe** y sigue el asistente. Reinicia si lo solicita.
- **Nintendo Switch Pro.** Sigue los pasos de instalación de Vibepollo que aparecen a continuación.

#### Instala el controlador virtual de Vibepollo

1. Descarga el instalador MSI para Windows x64 de una versión estable de Vibepollo. [Descarga oficial](https://github.com/Nonary/Vibepollo/releases/latest)
2. Abre el MSI y deja marcada la opción del **controlador de mando virtual**. Completa el asistente y reinicia Windows si lo solicita. El controlador de Vibepollo es gratuito y funciona sin activar una licencia. [Notas de instalación del proyecto](https://github.com/Nonary/Vibepollo/blob/master/release_notes/2.0.0.md)
3. Abre **Nintendo Switch 2 Pro Controller Bluetooth Adapter Windows-Linux.exe**, elige **2. Nintendo Switch Pro (Vibepollo)** y conecta el mando. En **Steam → Parámetros → Mando**, comprueba la detección y prueba los botones, las palancas y la vibración.

Nintendo Switch 2 Pro Controller Bluetooth Adapter Windows-Linux se comunica directamente con el controlador instalado. Si informa de que falta el controlador o de que el perfil es incompatible, comprueba que el componente de mando virtual esté instalado desde una versión estable reciente de Vibepollo. Puedes seguir usando **1. Xbox 360** con ViGEmBus.

### 2. Prepara Nintendo Switch 2 Pro Controller Bluetooth Adapter Windows-Linux

Necesitas Windows 11 x64 y Bluetooth activado.

**Desde el código fuente.** Clona el repositorio o extrae el ZIP del código fuente. Instala el [SDK de .NET 10 x64](https://dotnet.microsoft.com/es-es/download/dotnet/10.0) y ejecuta este comando en PowerShell desde la raíz del proyecto, donde está el archivo `VERSION`:

```powershell
dotnet publish "Code/Nintendo Switch 2 Pro Controller Bluetooth Adapter Windows-Linux.csproj" -c Release -r win-x64 --self-contained false -o Program
```

Cuando termine, abre **Nintendo Switch 2 Pro Controller Bluetooth Adapter Windows-Linux.exe** desde la carpeta **Program**. Conserva juntos los archivos de esa carpeta. Git ignora **Program**.

### 3. Conecta el mando y pruébalo en Steam

1. Cierra la versión anterior de Nintendo Switch 2 Pro Controller Bluetooth Adapter Windows-Linux y cualquier otra aplicación que esté usando el mando. Desenchufa su cable USB.
2. Abre **Nintendo Switch 2 Pro Controller Bluetooth Adapter Windows-Linux.exe** y elige un modo. Si ya vinculaste el mando con Nintendo Switch 2 Pro Controller Bluetooth Adapter Windows-Linux, pulsa **HOME**. Si no se conecta, mantén pulsado **SYNC**, junto al puerto USB-C, hasta que parpadeen las luces.
3. Cuando aparezca el aviso de conexión, abre **Steam → Parámetros → Mando**. Busca el perfil que seleccionaste y usa la prueba de entradas para comprobar los botones y palancas.
4. Si el juego lo necesita, activa Steam Input para el perfil elegido. Mantén Nintendo Switch 2 Pro Controller Bluetooth Adapter Windows-Linux abierto mientras juegas. Pulsa **Ctrl+C** al terminar.

En modo Xbox 360, el botón físico **B** de Nintendo, abajo, actúa como **A** de Xbox. Los dos modos transmiten botones, cruceta, palancas y gatillos digitales, y reciben órdenes de vibración del juego.

La vibración con el mando físico está confirmada en Steam con el perfil Nintendo Switch Pro (Vibepollo).

### Si Steam no lo muestra

- Pulsa **Windows+R**, escribe **joy.cpl** y pulsa **Intro**. Si el mando virtual aparece y responde ahí, abre Steam de nuevo y vuelve a probarlo en **Parámetros → Mando**.
- Si Nintendo Switch 2 Pro Controller Bluetooth Adapter Windows-Linux pide instalar ViGEmBus, completa el paso 1 y vuelve a abrirlo.
- Si el mando físico no conecta, comprueba que tenga batería, que Bluetooth esté activado y que las luces parpadeen al pulsar **SYNC**. Si lo agregaste desde los ajustes Bluetooth de Windows, quítalo allí y vuelve a usar **SYNC** con Nintendo Switch 2 Pro Controller Bluetooth Adapter Windows-Linux abierto.

## Linux

**Verificado en Bazzite.** Steam recibió botones y palancas del mando Xbox 360 virtual y se confirmó la vibración del mando físico con el parche de BlueZ y el manejo de efectos de evdev de esta versión.

Necesitas un PC con Bluetooth LE, BlueZ 5.55 o posterior en ejecución, Python 3.11 o posterior y Steam. La versión para Linux está en la carpeta **Linux** y crea un mando virtual con el mapeo de Xbox 360. Los botones, la cruceta, las palancas y los gatillos digitales usan el mismo mapeo que en Windows.

Esta versión incluye el reenvío de las órdenes de vibración Xbox del juego.

### Prepara el entorno

Desde la raíz del proyecto, en una terminal de tu sesión gráfica, ejecuta:

```bash
python3 -m venv .venv
.venv/bin/python -m pip install -r Linux/requirements.txt
sudo install -m 0644 Linux/70-switch2-pro-bluetooth-adapter.rules /etc/udev/rules.d/70-switch2-pro-bluetooth-adapter.rules
sudo udevadm control --reload-rules
```

La regla da acceso al mando virtual a la sesión gráfica activa. Si tu distribución instala Python sin el módulo `venv`, instala el paquete correspondiente antes de crear el entorno. Si `evdev` necesita compilarse, instala las herramientas de compilación y las cabeceras de Python y de la API de Linux de tu distribución.

Si falta `/dev/uinput`, ejecuta `sudo modprobe uinput`. Si tu usuario sigue sin permiso de escritura en ese dispositivo, ejecuta este comando (requiere la utilidad `setfacl` del paquete `acl`):

```bash
sudo setfacl -m "u:$(id -un):rw" /dev/uinput
```

Puede que tengas que repetir ese permiso si el sistema vuelve a crear `/dev/uinput`, por ejemplo tras un reinicio.

### Prepara BlueZ en Bazzite

La prueba se hizo en Bazzite estable 45.20261228 x86-64, con un adaptador Intel AX211 y `terra-bluez 5.87+1.git8750129efca8-2.fc45`, incluido en la imagen de Bazzite. El mando abría el enlace LE, pero la detección GATT se quedaba esperando la respuesta a la consulta de servicios secundarios. El parche omite esa consulta solo para el Switch 2 Pro y continúa descubriendo las características necesarias para los botones y la vibración. Se basa en la [propuesta de BlueZ](https://lore-kernel.gnuweeb.org/linux-bluetooth/20260403085555.23871-2-martinbts@gmx.net/T/) de Martin BTS.

Si usas esa compilación de Bazzite, comprueba el paquete con `rpm -qf /usr/libexec/bluetooth/bluetoothd`. Desde la raíz del proyecto, construye el binario con Podman, `curl`, `rpm2cpio` y `cpio`. El contenedor conserva los parches de Terra y añade el del mando. Ejecuta los comandos en orden y continúa solo si el paso anterior termina correctamente.

```bash
work=$(mktemp -d)
curl -fL 'https://repos.fyralabs.com/terra45-extras-source/terra-bluez-0%3A5.87%2B1.git8750129efca8-2.fc45.src.rpm' -o "$work/terra-bluez.src.rpm"
mkdir -p "$work/rpmbuild/SOURCES" "$work/rpmbuild/SPECS"
rpm2cpio "$work/terra-bluez.src.rpm" |
    (cd "$work/rpmbuild/SOURCES" && cpio -id --quiet)
cp Linux/bluez-bazzite/*.patch "$work/rpmbuild/SOURCES/"
cp Linux/bluez-bazzite/terra-bluez.spec "$work/rpmbuild/SPECS/"
podman run --rm -v "$work:/work:Z" registry.fedoraproject.org/fedora:45 bash -ec '
    spec=/work/rpmbuild/SPECS/terra-bluez.spec
    dnf -y install rpm-build dnf5-plugins gcc
    dnf -y builddep "$spec"
    rpmbuild -bb --define "_topdir /work/rpmbuild" "$spec"
'
mkdir "$work/extracted"
rpm2cpio "$work"/rpmbuild/RPMS/x86_64/terra-bluez-5*.rpm |
    (cd "$work/extracted" && cpio -id --quiet './usr/libexec/bluetooth/bluetoothd')
install -m 0755 "$work/extracted/usr/libexec/bluetooth/bluetoothd" Linux/bluez-bazzite/bluetoothd-switch2-v2
```

Instala el binario una sola vez. El script configura el servicio Bluetooth existente para cargarlo al arrancar y conserva el etiquetado de SELinux. Reinicia el equipo después de instalarlo.

```bash
sudo bash Linux/bluez-bazzite/bluez-switch2-arranque.sh instalar
```

Para volver al BlueZ de la imagen, ejecuta el mismo comando con `quitar` y reinicia. Para confirmar qué binario cargó Bazzite después de arrancar, usa `systemctl show bluetooth -p ExecStart`. Con el parche activo debe aparecer `/usr/local/libexec/bluetoothd-switch2`.

### Crea un acceso directo en el Escritorio

En KDE, ejecuta esto desde la raíz del proyecto después de crear `.venv`. El acceso directo abre la aplicación en una terminal. Si mueves el proyecto, vuelve a generar el acceso directo desde la nueva ubicación.

```bash
desktop=$(xdg-user-dir DESKTOP)
launcher="$desktop/Switch 2 Pro Bluetooth Adapter.desktop"
cat > "$launcher" <<EOF
[Desktop Entry]
Type=Application
Name=Switch 2 Pro Bluetooth Adapter
Exec="$PWD/.venv/bin/python" "$PWD/Linux/switch2_pro_bluetooth_adapter.py"
Path=$PWD
Icon=input-gaming
Terminal=true
EOF
chmod +x "$launcher"
```

### Conecta el mando y pruébalo en Steam

1. Activa Bluetooth y desenchufa el cable del mando. Abre el acceso directo del Escritorio o ejecuta `.venv/bin/python Linux/switch2_pro_bluetooth_adapter.py` desde la raíz del proyecto con tu usuario habitual.
2. Mantén pulsado **SYNC** hasta que parpadeen las luces la primera vez en este adaptador. Para una conexión posterior, pulsa **HOME**. Si tu adaptador se llama `hci1`, añade `--adapter hci1`.
3. Cuando aparezca el aviso de conexión, abre **Steam → Parámetros → Mando** y prueba los botones, las palancas y la vibración del mando Xbox 360. El B físico corresponde a A en Steam. Si el juego lo requiere, activa Steam Input para ese juego.
4. Mantén Nintendo Switch 2 Pro Controller Bluetooth Adapter Windows-Linux abierto mientras juegas. Pulsa **Ctrl+C** para terminar y retirar el mando virtual.

Si se pierde el enlace, el adaptador suelta los controles y busca el mando de nuevo sin retirar el dispositivo Xbox 360 virtual. Pulsa **HOME** si el mando está dormido.

## Guía para tocar el código

### Sigue una pulsación

| Etapa | Windows | Linux |
| --- | --- | --- |
| Arranque y preferencias | [Program.cs](Code/Program.cs) | [switch2_pro_bluetooth_adapter.py](Linux/switch2_pro_bluetooth_adapter.py) |
| Conexión Bluetooth | [BluetoothWindows.cs](Code/BluetoothWindows.cs) | [switch2_pro_bluetooth_adapter.py](Linux/switch2_pro_bluetooth_adapter.py), función `relay` |
| Lectura del informe del mando | [NintendoProtocol.cs](Code/NintendoProtocol.cs) | [nintendo_protocol.py](Linux/nintendo_protocol.py) |
| Entrega al mando virtual | [XboxVirtualController.cs](Code/XboxVirtualController.cs) o [VibepolloVirtualController.cs](Code/VibepolloVirtualController.cs) | [virtual_controller.py](Linux/virtual_controller.py) |

Cada informe del mando trae el estado de todos los botones y las cuatro coordenadas de las palancas. En Windows, [ControllerReportBuffer.cs](Code/ControllerReportBuffer.cs) guarda en orden los cambios de botones y toma las coordenadas del informe más reciente. [ControllerInputRelay.cs](Code/ControllerInputRelay.cs) lee ese búfer, detecta interrupciones y usa [ButtonOutput.cs](Code/ButtonOutput.cs) para que el juego tenga tiempo de ver una suelta entre dos pulsaciones. En Linux, [button_output.py](Linux/button_output.py) separa los cambios rápidos antes de enviarlos a `VirtualController.send`.

### Haz un ajuste pequeño

- **Mapeo.** Busca `ButtonMap` en [ControllerState.cs](Code/ControllerState.cs) o `BUTTON_MAP` en [virtual_controller.py](Linux/virtual_controller.py). El B físico está abajo y usa el bit 2. El perfil Xbox lo presenta como A y el perfil Nintendo como B.
- **Palancas.** Ajusta `StickDeadZone` en Windows o `STICK_DEAD_ZONE` en Linux para cambiar cuánto hay que mover la palanca antes de que responda. `LeftStickFullTilt` y `LEFT_STICK_FULL_TILT` controlan cuándo la palanca izquierda alcanza el máximo.
- **Pulsaciones rápidas en Windows.** `MinimumStateTime` en [ButtonOutput.cs](Code/ButtonOutput.cs) fija cuánto tiempo se mantiene visible el estado de un botón antes de invertirlo. `MaxHistoryAge` limita cuánto tiempo se guardan los cambios pendientes. `RequestLowLatency` en [BluetoothWindows.cs](Code/BluetoothWindows.cs) solicita informes Bluetooth más frecuentes. Los dos primeros valores actúan después de recibir el informe y el tercero afecta a la conexión.

Desde la raíz, ejecuta `dotnet run --project Tests/InputTiming.csproj -c Release` para comprobar los cambios de pulsación, alternancia y desconexión de Windows sin un mando físico. Luego recompila con el comando de la sección de Windows y comprueba la asignación en la prueba de entradas de Steam. Para ver lo que llega por Bluetooth antes de pasar por el mando virtual, arranca el ejecutable de Windows con `--solo-prueba`.
