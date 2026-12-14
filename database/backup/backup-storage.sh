#!/usr/bin/env bash
# CONBASE – backup of the file store (Storage:RootPath: documents, photos, BIM models, exports).
#   ./backup-storage.sh /var/lib/conbase/storage /backup/conbase
# Writes storage_<UTC timestamp>.tar.gz plus a SHA-256 file and verifies the archive can be listed.
# Take it right AFTER the database backup: rows may then point at a few newer files (harmless), never at missing ones.
set -euo pipefail
SRC="${1:?storage root}"; DEST="${2:?backup directory}"
[ -d "$SRC" ] || { echo "storage root not found: $SRC" >&2; exit 1; }
mkdir -p "$DEST"
STAMP="$(date -u +%Y%m%dT%H%M%SZ)"
OUT="$DEST/storage_$STAMP.tar.gz"
tar -C "$SRC" -czf "$OUT" .
( cd "$DEST" && sha256sum "$(basename "$OUT")" > "$(basename "$OUT").sha256" )
tar -tzf "$OUT" > /dev/null
( cd "$DEST" && sha256sum -c "$(basename "$OUT").sha256" )
echo "OK $OUT"
