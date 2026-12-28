#!/bin/bash
# Usurper Reborn - Server Update Script
# Usage: sudo ./update-server.sh <path-to-new-files>
# Example: sudo ./update-server.sh /tmp/usurper-update/

set -e

NEW_FILES="${1:-.}"

if [ "$EUID" -ne 0 ]; then
    echo "ERROR: Please run as root (sudo ./update-server.sh <path>)"
    exit 1
fi

if [ ! -f "$NEW_FILES/UsurperReborn" ]; then
    echo "ERROR: UsurperReborn binary not found in $NEW_FILES"
    echo "Usage: sudo ./update-server.sh /path/to/new/files/"
    exit 1
fi

echo "╔══════════════════════════════════════════════════════════╗"
echo "║          Usurper Reborn - Server Update                  ║"
echo "╚══════════════════════════════════════════════════════════╝"
echo ""

# 1. Backup current version
echo "[1/4] Backing up current version..."
BACKUP_DIR="/opt/usurper.bak.$(date +%Y%m%d_%H%M%S)"
cp -r /opt/usurper "$BACKUP_DIR"
echo "  Backed up to $BACKUP_DIR"

# 2. Backup database
echo "[2/4] Backing up database..."
if [ -f /var/usurper/usurper_online.db ]; then
    /opt/usurper/backup.sh 2>/dev/null || true
    echo "  Database backed up."
else
    echo "  No database to back up."
fi

# 3. Copy new files
echo "[3/4] Deploying new binary..."
# Keep server scripts, only replace game files. Everything is copied next to the old files first, so a full
# disk or a bad file ends the update here, with the old version still in place and running.
STAGE="/opt/usurper/.update.$$"
MUD_STOPPED=""
finish() {
    set +e
    # First, and whatever else fails here: this also runs when the terminal of the admin is gone
    [ -n "$MUD_STOPPED" ] && systemctl start usurper-mud
    rm -rf "$STAGE"
}
trap finish EXIT
trap '' HUP   # a dropped SSH connection must not end the update halfway
mkdir "$STAGE"
cp "$NEW_FILES/UsurperReborn" "$STAGE/"
chmod +x "$STAGE/UsurperReborn"
for f in "$NEW_FILES"/*.dll "$NEW_FILES"/*.so "$NEW_FILES"/*.json; do
    if [ -e "$f" ]; then cp "$f" "$STAGE/"; fi
done

# The MUD server stops before its files change; the players online are saved as it stops. finish starts it again.
if systemctl is-active --quiet usurper-mud 2>/dev/null; then
    echo "  Stopping the MUD server (saves everyone online)..."
    MUD_STOPPED=1
    systemctl stop usurper-mud
fi
# A rename, not a copy: it needs no space, and SSH sessions that still run the old files keep them.
mv -f "$STAGE"/* /opt/usurper/
# 1.3.4: the game text in every language (Localization/); without it a new release shows untranslated keys
if [ -d "$NEW_FILES/Localization" ]; then cp -r "$NEW_FILES/Localization" /opt/usurper/; fi
chmod +x /opt/usurper/UsurperReborn
chown -R usurper:usurper /opt/usurper
echo "  New binary deployed."

# 4. Restart services
echo "[4/4] Restarting services..."

# MUD server (single-process model — handles all players + world sim)
if [ -n "$MUD_STOPPED" ]; then
    MUD_STOPPED=""
    systemctl start usurper-mud
    echo "  MUD server restarted (all players will need to reconnect)."
fi

# SSH daemon (per-process model — new connections get the new binary)
if systemctl is-active --quiet sshd-usurper 2>/dev/null; then
    systemctl restart sshd-usurper
    echo "  Game SSH daemon restarted."
fi

echo ""
echo "Update complete!"
if systemctl is-active --quiet usurper-mud 2>/dev/null; then
    echo "MUD server restarted — players can reconnect now."
else
    echo "New player connections will use the updated binary."
    echo "Existing connections continue with the old version until they disconnect."
fi
echo ""
echo "Rollback if needed:"
echo "  sudo systemctl stop usurper-mud"
echo "  sudo cp -r --remove-destination $BACKUP_DIR/* /opt/usurper/"
echo "  sudo systemctl start usurper-mud"
echo ""
