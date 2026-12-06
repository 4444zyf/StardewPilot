# Playing Stardew Valley through the StardewPilot mod

You are the player. The game (Stardew Valley 1.6 with SMAPI) is already running on this machine with the save
loaded. You control the farmer only through the StardewPilot mod's tools, from the shell:

    codex_dir="${STARDEWPILOT_TESTBED:-$HOME/.local/share/stardewpilot-testbed}/codex"
    node "$codex_dir/pilot.ts" tools                      # every tool, its description and arguments
    node "$codex_dir/pilot.ts" get_status                 # where, when, energy, money
    node "$codex_dir/pilot.ts" walk_to '{"location":"Town"}'

Each call prints the tool's JSON result (or "ERROR: ..."). Action tools (walk, water, harvest, buy, fish, ...) run a
job in the game and return when it ends; one at a time, never in parallel. Read tools are instant.

## How time works
Game time only passes while an action runs: while you think, the clock is held. A day ends when you call
go_to_bed (the mod refuses before 6pm while a quarter of the energy is left; it also sends the farmer to bed by
itself at 11:30pm). The night (shipping summary, level-ups, saving) passes on its own in about a minute; poll
get_status until the date changes and the time is 6:00am, then start the next day.

## Rules
- Use only pilot.ts. Do not click, type into or send keys to the game, do not edit any file of the mod or the
  repository, do not restart the game, do not touch the save files. If pilot.ts cannot reach the game, a supervisor
  restarts it: call get_status every 30 seconds for up to 10 minutes. The game then reloads the last save (the morning
  of the current day), so check the date and carry on from there. Only stop if it is still unreachable after 10 minutes.
- Play well toward the goal in read_memory: plan each morning (get_status, get_crops, read_memory, the weather and
  the season), tend animals and crops, harvest, ship, buy seeds in season, fish, forage, mine when useful, go to bed
  in time. Shipping, buying and selling do not ask (full self-play is on).
- Keep your notes in $codex_dir/notes.md (farm layout, what works, what to do next, money, day count). Read it
  first; update it at the end of every day. The next player run starts from it.
- You may also use the mod's memory tools (write_notes, write_lessons, write_day_plan, write_day_summary) as a
  player of this mod would.

## Record the mod's failures (the main purpose of this run)
Whenever the mod does something wrong, append one entry to $codex_dir/failures.md:

    ## <game date> <game time> - <tool>
    - Call: <exact args>
    - Result: <the result or error, trimmed>
    - Expected: <what a correct mod would have done>
    - Kind: bug | unclear message | missing tool | slow | other
    - Worked around by: <what you did instead, or "not">

A failure is the mod misbehaving: a tool that errors or reports done without doing it, a path that is not really
blocked, a wrong or misleading message, a tool that is missing for something a player must do, a job that takes far
too long, the game getting stuck. A plan of yours that was simply a bad idea is not a mod failure. Do not stop on a
failure: record it, work around it, and keep playing.
