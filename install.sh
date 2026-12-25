#!/bin/bash
# Duckov Human Soldiers. Installer for macOS (Steam and Mac App Store).
#
#   curl -fsSL https://raw.githubusercontent.com/tyvon/duckov-human-soldiers/main/install.sh | bash
#
# Remove the mod:
#   curl -fsSL https://raw.githubusercontent.com/tyvon/duckov-human-soldiers/main/install.sh | bash -s -- --uninstall
#
# Game in an unusual place: put DUCKOV_APP="/path/to/Duckov.app" before "bash".
# The script changes only the DuckovHumanSoldiers folder inside the game's Mods folder.
set -euo pipefail

MOD="DuckovHumanSoldiers"
URL="${DHS_URL:-https://github.com/tyvon/duckov-human-soldiers/releases/latest/download/DuckovHumanSoldiers.zip}"

say()  { printf '%s\n' "$*"; }
fail() { printf 'Error: %s\n' "$*" >&2; exit 1; }

find_game() {
  if [[ -n "${DUCKOV_APP:-}" ]]; then
    [[ -d "$DUCKOV_APP/Contents" ]] || fail "no game at $DUCKOV_APP"
    printf '%s\n' "$DUCKOV_APP"
    return
  fi
  local steam="$HOME/Library/Application Support/Steam/steamapps/common" app
  for app in /Applications/Duckov.app "$HOME/Applications/Duckov.app" "$steam"/*[Dd]uckov*/*.app; do
    if [[ -d "$app/Contents" ]]; then printf '%s\n' "$app"; return; fi
  done
  fail "Escape from Duckov was not found. Set DUCKOV_APP to the path of the game and try again."
}

# Runs a command directly when the Mods folder is writable, otherwise through sudo.
as_owner() {
  if [[ -w "$MODS" || ( ! -e "$MODS" && -w "$GAME/Contents" ) ]]; then "$@"; else sudo "$@"; fi
}

main() {
  if [[ "$(uname -s)" != "Darwin" && -z "${DUCKOV_APP:-}" ]]; then
    fail "this script is for macOS. On Windows use install.ps1."
  fi
  GAME="$(find_game)"
  MODS="$GAME/Contents/Mods"
  DEST="$MODS/$MOD"
  say "Game: $GAME"

  if [[ "${1:-}" == "--uninstall" ]]; then
    [[ -d "$DEST" ]] || { say "The mod is not installed here."; return; }
    as_owner rm -rf "$DEST"
    say "Duckov Human Soldiers was removed. The ducks are back."
    return
  fi

  TMP="$(mktemp -d)"
  trap 'rm -rf "$TMP"' EXIT
  say "Downloading the latest release..."
  curl -fL --progress-bar "$URL" -o "$TMP/mod.zip" || fail "download failed: $URL"
  unzip -q "$TMP/mod.zip" -d "$TMP/unpacked" || fail "the archive is damaged, try again"
  [[ -f "$TMP/unpacked/$MOD/$MOD.dll" && -f "$TMP/unpacked/$MOD/info.ini" ]] || fail "unexpected archive contents"

  # Keep the player's settings: the old file is saved next to the new one.
  if [[ -f "$DEST/config.ini" ]] && ! cmp -s "$DEST/config.ini" "$TMP/unpacked/$MOD/config.ini"; then
    cp "$DEST/config.ini" "$TMP/unpacked/$MOD/config.old.ini"
    say "Your previous settings are saved as config.old.ini."
  fi

  if [[ ! -w "$MODS" && ! ( ! -e "$MODS" && -w "$GAME/Contents" ) ]]; then say "macOS may ask for your password: the game folder is protected."; fi
  as_owner mkdir -p "$MODS"
  as_owner rm -rf "$DEST"
  as_owner cp -R "$TMP/unpacked/$MOD" "$DEST" || fail "could not copy the mod. Allow your terminal under System Settings > Privacy & Security > App Management and try again."
  say "Installed: $DEST"
  say "Start the game, open Mods in the main menu and turn on Duckov Human Soldiers."
}

main "$@"
