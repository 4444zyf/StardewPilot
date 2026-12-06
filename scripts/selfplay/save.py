"""Inspect a morning save or prepare a renamed working copy using the game's XML."""
import json
import re
import shutil
import sys
import unicodedata
import xml.etree.ElementTree as ET
from pathlib import Path
from xml.dom import minidom

SELF_PLAY_FLAG = "StardewPilot/SelfPlayOn"


def memory_name(farm, world_id):
    word_categories = {"Ll", "Lu", "Lt", "Lo", "Lm", "Mn", "Nd", "Pc"}
    return "".join(c if c == "-" or unicodedata.category(c) in word_categories else "_" for c in f"{farm}_{world_id}")


def inspect(path):
    save = ET.parse(path).getroot()
    farmer = save.find("player")
    world_id = save.findtext("uniqueIDForThisGame", "")
    if not re.fullmatch(r"[0-9]+", world_id) or farmer is None:
        raise ValueError("Missing world ID or player in save")
    farm = farmer.findtext("farmName", "")
    weather = next((item.findtext("value/LocationWeather/weather/string")
                    for item in save.findall("locationWeather/item")
                    if item.findtext("key/string") == "Default"), None)
    buildings = sorted(b.findtext("buildingType", "") for b in save.findall("locations/GameLocation/buildings/Building"))
    tool_types = {"Axe", "Hoe", "Pickaxe", "WateringCan", "Pan", "FishingRod", "MeleeWeapon"}
    tools = {}
    for item in [*farmer.findall("items/Item"), farmer.find("toolBeingUpgraded")]:
        if item is None:
            continue
        kind = item.get("{http://www.w3.org/2001/XMLSchema-instance}type", "")
        if kind in tool_types:
            tools[kind] = max(tools.get(kind, 0), int(item.findtext("upgradeLevel", "0")))
    print(json.dumps({
        "worldId": world_id, "farm": farm, "memoryName": memory_name(farm, world_id),
        "playerId": farmer.findtext("UniqueMultiplayerID"),
        "date": f"Y{save.findtext('year')}-{save.findtext('currentSeason')}-{int(save.findtext('dayOfMonth')):02d}",
        "money": int(farmer.findtext("money", "0")),
        "backpackSlots": int(farmer.findtext("maxItems", "12")),
        "buildings": buildings, "tools": tools, "weather": weather,
        "luck": float(save.findtext("dailyLuck")) if save.findtext("dailyLuck") else None,
    }))


def rename_farm(path, farm):
    # Keep namespace declarations and prefixes (including those inside xsi:type values).
    with minidom.parse(str(path)) as doc:
        for node in doc.getElementsByTagName("farmName"):
            while node.firstChild:
                node.removeChild(node.firstChild)
            node.appendChild(doc.createTextNode(farm))
        for node in list(doc.getElementsByTagName("item")):
            if node.parentNode.nodeName != "modData":
                continue
            if any(key.firstChild and key.firstChild.nodeValue == SELF_PLAY_FLAG
                   for key in node.getElementsByTagName("string")):
                node.parentNode.removeChild(node)
        path.write_bytes(doc.toxml(encoding="utf-8"))


def clone(source, source_name, destination):
    shutil.copytree(source, destination)
    farm = destination.name.split("_", 1)[0]
    for suffix in ("", "_old"):
        path = destination / (source_name + suffix)
        if path.exists():
            path = path.rename(destination / (destination.name + suffix))
            rename_farm(path, farm)
        info = destination / ("SaveGameInfo" + suffix)
        if info.exists():
            rename_farm(info, farm)


if __name__ == "__main__":
    try:
        operation, *args = sys.argv[1:]
        if operation == "inspect":
            inspect(Path(args[0]))
        elif operation == "clone":
            clone(Path(args[0]), args[1], Path(args[2]))
        else:
            raise ValueError("Unknown save operation")
    except (OSError, ValueError, ET.ParseError) as error:
        sys.exit(f"Save XML: {error}")
