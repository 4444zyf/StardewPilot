import { homedir } from "node:os";
import { join, resolve } from "node:path";

export const testbed = () => resolve(process.env.STARDEWPILOT_TESTBED || join(homedir(), ".local/share/stardewpilot-testbed"));
// STARDEWPILOT_GAME_DIR and STARDEWPILOT_SAVES_DIR stand in for the player's own install and Saves folder (a sandbox for tests).
export const installedGame = () => resolve(process.env.STARDEWPILOT_GAME_DIR || join(homedir(), ".steam/debian-installation/steamapps/common/Stardew Valley"));
export const installedMod = () => join(installedGame(), "Mods", "StardewPilot");
export const realSaves = () => resolve(process.env.STARDEWPILOT_SAVES_DIR || join(homedir(), ".config", "StardewValley", "Saves"));
