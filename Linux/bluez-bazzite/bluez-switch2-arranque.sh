#!/usr/bin/env bash
set -euo pipefail

binary=/usr/local/libexec/bluetoothd-switch2
dropin=/etc/systemd/system/bluetooth.service.d/90-switch2-pro.conf

if (( EUID != 0 )); then
    echo "Ejecuta este script con sudo." >&2
    exit 1
fi

case "${1:-}" in
    instalar)
        source_binary="$(dirname -- "${BASH_SOURCE[0]}")/bluetoothd-switch2-v2"
        test -x "$source_binary"
        install -D -o root -g root -m 0755 "$source_binary" "$binary"
        if [[ $(matchpathcon -n "$binary") != *:bluetooth_exec_t:* ]]; then
            semanage fcontext -a -f f -t bluetooth_exec_t "$binary"
        fi
        restorecon -v "$binary"
        install -d -m 0755 "$(dirname -- "$dropin")"
        install -m 0644 /dev/stdin "$dropin" <<'UNIT'
[Service]
ExecStart=
ExecStart=/usr/local/libexec/bluetoothd-switch2
UNIT
        restorecon -v "$dropin"
        systemctl daemon-reload
        echo "BlueZ parcheado se usará la próxima vez que arranque el servicio."
        ;;
    quitar)
        rm -f -- "$dropin"
        systemctl daemon-reload
        echo "BlueZ del sistema se usará tras reiniciar el equipo."
        ;;
    *)
        echo "Uso: $0 instalar|quitar" >&2
        exit 2
        ;;
esac
