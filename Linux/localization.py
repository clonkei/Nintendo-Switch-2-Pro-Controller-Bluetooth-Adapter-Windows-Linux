APPLICATION_NAME = "Nintendo Switch 2 Pro Controller Bluetooth Adapter Windows-Linux"


_language = "en"


def set_language(language):
    """Select the language used by text and shared console messages."""
    global _language
    _language = language if language in ("en", "es") else "en"


def text(english, spanish):
    return spanish if _language == "es" else english


def restart_message():
    return text(
        f"Preferences cleared. Restart {APPLICATION_NAME} to configure it again.",
        f"Preferencias borradas. Reinicia {APPLICATION_NAME} para volver a configurarlo.",
    )
