#!/bin/bash
# Restart the game or the keeper if either dies during the Codex run. Logs to guard.log.
codex_dir="${STARDEWPILOT_TESTBED:-$HOME/.local/share/stardewpilot-testbed}/codex"
cd -- "$codex_dir" || exit 1
while true; do
  if ! pgrep -x StardewModdingA >/dev/null; then
    echo "$(date +%T) game not running: restarting" >> guard.log
    (cd /home/sebastian/projects/StardewPilot && PATH=$HOME/.local/bin:$PATH DISPLAY=:1 scripts/restart-game.sh >> "$codex_dir/guard.log" 2>&1)
    sleep 20; DISPLAY=:1 xdotool windowactivate $(DISPLAY=:1 xdotool search --name "^Stardew Valley 1" | head -1) 2>/dev/null
  fi
  if ! pgrep -f "node keeper.ts" >/dev/null; then
    echo "$(date +%T) keeper not running: restarting" >> guard.log
    setsid nohup node keeper.ts >> keeper.log 2>&1 &
  fi
  sleep 30
done
