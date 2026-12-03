#!/usr/bin/env bash
# start-apps.sh — wrapper gon cho start-apps.py (de hook worker / cron goi)
set -euo pipefail
cd "$(dirname "$0")"
python3 start-apps.py "$@"
