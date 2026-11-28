# Versionado de Nintendo Switch 2 Pro Controller Bluetooth Adapter Windows-Linux

- `VERSION` es la fuente de la versión para Windows y Linux. Incluye su incremento en cada cambio que afecte al aplicativo, aunque solo afecte a una plataforma.
- Usa `MAJOR.MINOR.PATCH`: incrementa PATCH para correcciones, MINOR para funciones compatibles y MAJOR para cambios incompatibles. Reinicia los componentes inferiores al incrementar uno superior.
- Publica de nuevo el ejecutable de Windows cuando cambie `VERSION`, para que el binario distribuido y las dos consolas indiquen la misma versión.
- Los cambios solo de documentación y las recompilaciones del mismo código conservan la versión.
