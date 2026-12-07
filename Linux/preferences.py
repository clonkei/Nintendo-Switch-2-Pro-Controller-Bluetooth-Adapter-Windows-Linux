import json
import os
import tempfile
from pathlib import Path


def config_root():
    """Use the configured XDG directory if it is absolute, otherwise use ~/.config."""
    config = os.environ.get("XDG_CONFIG_HOME")
    return Path(config) if config and Path(config).is_absolute() else Path.home() / ".config"


def preference_path():
    return config_root() / "switch2-pro-bluetooth-adapter" / "preferences.json"


def legacy_path():
    return config_root() / "mando-directo" / "preferences.json"


def load_language():
    """Read the saved language, migrating settings from the previous application name if needed."""
    path = preference_path()
    old_path = legacy_path()
    if not path.exists() and old_path.is_file():
        path.parent.mkdir(parents=True, exist_ok=True)
        try:
            old_path.rename(path)
        except FileNotFoundError:
            pass
    try:
        preferences = json.loads(path.read_text(encoding="utf-8"))
    except (FileNotFoundError, ValueError):
        return None
    language = preferences.get("language") if isinstance(preferences, dict) else None
    return language if language in ("en", "es") else None


def save_language(language):
    """Replace the settings file only after the new JSON has been written successfully."""
    path = preference_path()
    path.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.NamedTemporaryFile(mode="w", encoding="utf-8", dir=path.parent, delete=False) as temporary:
        temporary_path = Path(temporary.name)
        try:
            json.dump({"language": language}, temporary)
            temporary.close()
            temporary_path.replace(path)
        finally:
            temporary_path.unlink(missing_ok=True)


def clear_preferences():
    legacy_path().unlink(missing_ok=True)
    preference_path().unlink(missing_ok=True)
