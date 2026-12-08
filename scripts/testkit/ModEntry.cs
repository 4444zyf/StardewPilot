using System.Collections.Generic;
using System;
using System.Linq;
using System.IO;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Locations;
using StardewValley.Objects;
using SObject = StardewValley.Object;

namespace TestKit;

/// <summary>Dev-only fixtures for StardewPilot tests. Commands write to a file trigger so no typing is needed.</summary>
public sealed class ModEntry : Mod
{
    public override void Entry(IModHelper helper)
    {
        string? directory = Environment.GetEnvironmentVariable("NIGHT_TK_DIR");
        string? replay = Environment.GetEnvironmentVariable("NIGHT_REPLAY_ID");
        string? save = Environment.GetEnvironmentVariable("NIGHT_SAVE_ID");
        if (string.IsNullOrEmpty(directory) || !Path.IsPathFullyQualified(directory)
            || string.IsNullOrEmpty(replay) || string.IsNullOrEmpty(save))
            return;

        string trigger = Path.Combine(directory, "tk.cmd");
        string response = Path.Combine(directory, "tk.out");
        helper.Events.GameLoop.UpdateTicked += (_, e) =>
        {
            if (!e.IsMultipleOf(30) || !File.Exists(trigger)) return;
            string reply;
            try
            {
                string command = ReplayCommand.Parse(File.ReadAllText(trigger), replay, save,
                    Context.IsWorldReady ? Constants.SaveFolderName ?? "" : "");
                string[] args = command.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                this.outText = "";
                this.Run(args);
                reply = "ok " + command + this.outText;
            }
            catch (Exception ex)
            {
                reply = "error " + ex.Message;
            }
            string pending = response + ".tmp";
            File.WriteAllText(pending, reply);
            File.Move(pending, response, overwrite: true);
            File.Delete(trigger);
        };
    }

    private void Run(string[] args)
    {
        if (!Context.IsWorldReady) throw new Exception("no save");
        switch (args.FirstOrDefault())
        {
            case "storage": this.Storage(); break;
            case "gifts":
                {
                    var f = Game1.player.friendshipData[args[1]];
                    f.GiftsThisWeek = int.Parse(args[2]);
                    f.GiftsToday = int.Parse(args[3]);
                    break;
                }
            case "allow":
                {
                    var info = this.Helper.ModRegistry.Get("4444zyf.StardewPilot")!;
                    object mod = info.GetType().GetProperty("Mod")!.GetValue(info)!;
                    object cfg = this.Helper.Reflection.GetField<object>(mod, "config").GetValue();
                    object auto = cfg.GetType().GetProperty("Autopilot")!.GetValue(cfg)!;
                    object allow = auto.GetType().GetProperty("AlwaysAllow")!.GetValue(auto)!;
                    allow.GetType().GetProperty(args[1])!.SetValue(allow, bool.Parse(args[2]));
                    break;
                }
            case "cfg":
                {
                    var info = this.Helper.ModRegistry.Get("4444zyf.StardewPilot")!;
                    object mod = info.GetType().GetProperty("Mod")!.GetValue(info)!;
                    object cfg = this.Helper.Reflection.GetField<object>(mod, "config").GetValue();
                    var prop = cfg.GetType().GetProperty(args[1])!;
                    prop.SetValue(cfg, Convert.ChangeType(args[2], prop.PropertyType));
                    break;
                }
            case "cfg2":
                {
                    var info = this.Helper.ModRegistry.Get("4444zyf.StardewPilot")!;
                    object mod = info.GetType().GetProperty("Mod")!.GetValue(info)!;
                    object cfg = this.Helper.Reflection.GetField<object>(mod, "config").GetValue();
                    object section = cfg.GetType().GetProperty(args[1])!.GetValue(cfg)!;
                    var prop = section.GetType().GetProperty(args[2])!;
                    prop.SetValue(section, Convert.ChangeType(args[3], prop.PropertyType));
                    break;
                }
            case "animals": this.Animals(); break;
            case "hold": { int i = Game1.player.Items.ToList().FindIndex(x => x?.QualifiedItemId == args[1]); if (i >= 0) Game1.player.CurrentToolIndex = i; break; }
            case "milk":
                foreach (var b in Game1.getFarm().buildings)
                    if (b.GetIndoors() is AnimalHouse h)
                        foreach (var a in h.animals.Values.Concat(Game1.getFarm().animals.Values))
                            if (a.type.Value.Contains("Cow")) a.currentProduce.Value = "184";
                break;
            case "nohay":
                Game1.getFarm().piecesOfHay.Value = 0;
                foreach (var b in Game1.getFarm().buildings)
                    if (b.GetIndoors() is AnimalHouse h)
                        foreach (var k in h.objects.Pairs.Where(p => p.Value.QualifiedItemId == "(O)178").Select(p => p.Key).ToList())
                            h.objects.Remove(k);
                break;
            case "machines":
                {
                    Farm farm = Game1.getFarm();
                    Point door = farm.GetMainFarmHouseEntry();
                    Point near = new(door.X - 4, door.Y + 3);
                    for (int i = 0; i < 2; i++)
                    {
                        var keg = (SObject)ItemRegistry.Create("(BC)12");
                        keg.TileLocation = FreeTile(farm, near, i);
                        farm.objects.Add(keg.TileLocation, keg);
                    }
                    var furnace = (SObject)ItemRegistry.Create("(BC)13");
                    furnace.TileLocation = FreeTile(farm, near, 2);
                    farm.objects.Add(furnace.TileLocation, furnace);
                    Game1.player.addItemToInventory(ItemRegistry.Create("(O)304", 3)); // Hops
                    Game1.player.addItemToInventory(ItemRegistry.Create("(O)378", 10)); // Copper Ore
                    this.Monitor.Log($"Machines near {near}", LogLevel.Info);
                    break;
                }
            case "coopchest":
                {
                    var b = Game1.getFarm().buildings.First(x => x.buildingType.Value == "Coop");
                    var house = b.GetIndoors();
                    var chest = new Chest(true, FreeTile(house, new Point(3, 6)));
                    chest.addItem(ItemRegistry.Create("(O)382", 7)); // Coal
                    house.objects.Add(chest.TileLocation, chest);
                    this.Monitor.Log($"Coop chest at {chest.TileLocation} in {house.NameOrUniqueName}", LogLevel.Info);
                    break;
                }
            case "meet": Game1.player.friendshipData.TryAdd(args[1], new Friendship()); break;
            case "mail": Game1.player.mailReceived.Add(args[1]); break;
            case "bring":
                {
                    NPC npc = Game1.getCharacterFromName(args[1]);
                    Point p = Game1.player.TilePoint;
                    Game1.warpCharacter(npc, Game1.currentLocation, new Vector2(p.X + 1, p.Y));
                    npc.Halt();
                    npc.controller = null;
                    break;
                }
            case "bringanimal":
                {
                    foreach (FarmAnimal a in Game1.currentLocation.animals.Values)
                        if (a.Name == args[1])
                        {
                            Point p = Game1.player.TilePoint;
                            a.Position = new Vector2((p.X + 1) * 64, p.Y * 64);
                            a.Halt();
                            a.controller = null;
                        }
                    break;
                }
            case "ship": Game1.getFarm().getShippingBin(Game1.player).Add(ItemRegistry.Create(args[1], int.Parse(args[2]))); break;
            case "p0":
                {
                    const string Key = "StardewPilot/ChestId";
                    var found = new List<string>();
                    Utility.ForEachLocation(l => { foreach (var pair in l.objects.Pairs) if (pair.Value is Chest c && c.modData.ContainsKey(Key)) found.Add($"{l.NameOrUniqueName} {pair.Key.X},{pair.Key.Y} {c.QualifiedItemId} id={c.modData[Key]} items={c.Items.Count}"); return true; });
                    Chest? Tagged() { Chest? r = null; Utility.ForEachLocation(l => { foreach (var o in l.objects.Values) if (o is Chest c && c.modData.ContainsKey(Key)) r = c; return r == null; }); return r; }
                    switch (args[1])
                    {
                        case "stamp":
                            {
                                var c = Game1.getFarm().objects.Values.OfType<Chest>().First(c => c.playerChest.Value && c.QualifiedItemId == "(BC)130" && c.Items.Count > 0);
                                c.modData[Key] = "p0test";
                                this.Out($"stamped {c.TileLocation}");
                                return;
                            }
                        case "kick": this.Out($"kick {Tagged()!.TryMoveToSafePosition(1)}"); break;
                        case "upgrade":
                            {
                                var c = Tagged()!;
                                this.Out($"upgrade {c.performObjectDropInAction(ItemRegistry.Create("(BC)BigChest"), false, Game1.player)}");
                                break;
                            }
                    }
                    found.Clear();
                    Utility.ForEachLocation(l => { foreach (var pair in l.objects.Pairs) if (pair.Value is Chest c && c.modData.ContainsKey(Key)) found.Add($"{l.NameOrUniqueName} {pair.Key.X},{pair.Key.Y} {c.QualifiedItemId} id={c.modData[Key]} items={c.Items.Count}"); return true; });
                    this.Out("found: " + string.Join(" | ", found));
                    return;
                }
            case "chests":
                Utility.ForEachLocation(l =>
                {
                    foreach (var pair in l.objects.Pairs)
                        if (pair.Value is Chest c)
                            this.Out($"{l.NameOrUniqueName} {pair.Key.X},{pair.Key.Y} {c.QualifiedItemId} {c.SpecialChestType}: " + string.Join(", ", c.Items.Where(i => i != null).Select(i => $"{i.QualifiedItemId}[{i.Category}]x{i.Stack}")));
                    if (l.GetFridge(false) is { } f)
                        this.Out($"{l.NameOrUniqueName} fridge: " + string.Join(", ", f.Items.Where(i => i != null).Select(i => $"{i.QualifiedItemId}[{i.Category}]x{i.Stack}")));
                    return true;
                });
                this.Out("backpack: " + string.Join(", ", Game1.player.Items.Select((i, n) => i == null ? null : $"{n}:{i.QualifiedItemId}x{i.Stack}").Where(x => x != null)) + $" max={Game1.player.MaxItems} hand={Game1.player.CurrentToolIndex}");
                break;
            case "place":
                {
                    // place <bigcraftable id> <x> <y> [item id count]...: a container on the current map
                    var c = new Chest(true, new Microsoft.Xna.Framework.Vector2(int.Parse(args[2]), int.Parse(args[3])), args[1].Replace("(BC)", ""));
                    for (int k = 4; k + 1 < args.Length; k += 2) c.addItem(ItemRegistry.Create(args[k], int.Parse(args[k + 1])));
                    Game1.currentLocation.objects[c.TileLocation] = c;
                    this.Out($"placed {c.SpecialChestType} at {c.TileLocation} in {Game1.currentLocation.NameOrUniqueName}");
                    break;
                }
            case "backpack": Game1.player.increaseBackpackSize(int.Parse(args[1])); break;
            case "open": ((Chest)Game1.currentLocation.objects[new Microsoft.Xna.Framework.Vector2(int.Parse(args[1]), int.Parse(args[2]))]).ShowMenu(); break;
            case "toopen":
                {
                    // toopen <id> <n> [trash]: move n of an item from the backpack into the open chest menu's chest (or just remove it: trash)
                    var item = Game1.player.Items.First(i => i?.QualifiedItemId == args[1]);
                    int n = int.Parse(args[2]);
                    var part = item.getOne(); part.Stack = n;
                    if (args.Length < 4) ((Chest)((StardewValley.Menus.ItemGrabMenu)Game1.activeClickableMenu).context).addItem(part);
                    Game1.player.Items.ReduceId(args[1], n);
                    break;
                }
            case "close": Game1.activeClickableMenu?.exitThisMenu(); break;
            case "spawn":
                {
                    // spawn <id> x y: forage on the current map
                    var o = ItemRegistry.Create<SObject>(args[1]);
                    o.IsSpawnedObject = true;
                    o.CanBeGrabbed = true;
                    var t = new Vector2(int.Parse(args[2]), int.Parse(args[3]));
                    o.TileLocation = t;
                    Game1.currentLocation.objects[t] = o;
                    break;
                }
            case "day": Game1.dayOfMonth = int.Parse(args[1]); Game1.stats.DaysPlayed = (uint)(Game1.stats.DaysPlayed + 0); break;
            case "padtest":
                {
                    // padtest stick|trigger ticks: SMAPI's controller state reports a tilted stick or a pulled trigger for a few ticks
                    // (set before each update, after SMAPI reads the real controller), as a controller would.
                    bool stick = args[1] == "stick";
                    var pad = new Microsoft.Xna.Framework.Input.GamePadState(
                        new Microsoft.Xna.Framework.Input.GamePadThumbSticks(stick ? new Vector2(0.9f, 0) : Vector2.Zero, Vector2.Zero),
                        new Microsoft.Xna.Framework.Input.GamePadTriggers(0, stick ? 0 : 0.9f),
                        new Microsoft.Xna.Framework.Input.GamePadButtons((Microsoft.Xna.Framework.Input.Buttons)0),
                        new Microsoft.Xna.Framework.Input.GamePadDPad());
                    var prop = Game1.input.GetType().GetProperty("ControllerState", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)!;
                    int left = int.Parse(args[2]);
                    EventHandler<StardewModdingAPI.Events.UpdateTickingEventArgs>? h = null;
                    h = (_, _) =>
                    {
                        if (--left <= 0) { this.Helper.Events.GameLoop.UpdateTicking -= h; this.Monitor.Log("TestKit: pad released", LogLevel.Info); return; }
                        prop.SetValue(Game1.input, pad);
                    };
                    this.Helper.Events.GameLoop.UpdateTicking += h;
                    this.Out($"fake pad ({args[1]}) for {left} ticks, connected={pad.IsConnected}, reads {Game1.input.GetType().Name}");
                    break;
                }
            case "canmove": this.Out($"canMove={StardewModdingAPI.Context.CanPlayerMove} usingTool={Game1.player.UsingTool} fishing={(Game1.player.CurrentTool as StardewValley.Tools.FishingRod)?.isFishing} festivalDay={Utility.isFestivalDay()} festival={Game1.isFestival()} date={Game1.currentSeason} {Game1.dayOfMonth} loc={Game1.currentLocation.NameOrUniqueName}"); break;
            case "stampat":
                {
                    // stampat x y id: give the chest on this tile of the current map a routine chest id
                    var c = (Chest)Game1.currentLocation.objects[new Microsoft.Xna.Framework.Vector2(int.Parse(args[1]), int.Parse(args[2]))];
                    c.modData["StardewPilot/ChestId"] = args[3];
                    this.Out($"stamped {args[3]} at {c.TileLocation} in {Game1.currentLocation.NameOrUniqueName}");
                    break;
                }
            case "stand": Game1.player.setTileLocation(new Vector2(int.Parse(args[1]), int.Parse(args[2]))); break;
            case "act":
                {
                    // act x y: the player presses the action button on a tile (as a hand press does)
                    var t = new xTile.Dimensions.Location(int.Parse(args[1]), int.Parse(args[2]));
                    this.Out($"act {Game1.currentLocation.checkAction(t, Game1.viewport, Game1.player)}");
                    break;
                }
            case "machine":
                {
                    // machine <id> x y [output id]: a machine on the current map, ready with the output when given
                    var m = ItemRegistry.Create<SObject>(args[1]);
                    var t = new Vector2(int.Parse(args[2]), int.Parse(args[3]));
                    m.TileLocation = t;
                    Game1.currentLocation.objects[t] = m;
                    if (args.Length > 4)
                    {
                        m.heldObject.Value = ItemRegistry.Create<SObject>(args[4]);
                        m.MinutesUntilReady = 0;
                        m.readyForHarvest.Value = true;
                    }
                    break;
                }
            case "objat":
                {
                    var t = new Vector2(int.Parse(args[1]), int.Parse(args[2]));
                    this.Out(Game1.currentLocation.objects.TryGetValue(t, out var o) ? $"{o.QualifiedItemId} held={o.heldObject.Value?.QualifiedItemId} ready={o.readyForHarvest.Value} spawned={o.IsSpawnedObject}" : "none");
                    break;
                }
            case "answer":
                {
                    // answer <key>: answer the open question box
                    var after = Game1.currentLocation.afterQuestion;
                    Game1.activeClickableMenu?.exitThisMenu(false);
                    Game1.currentLocation.afterQuestion = null;
                    after?.Invoke(Game1.player, args[1]);
                    // Closing the box from code skips the game's own release of the farmer.
                    if (Game1.activeClickableMenu == null)
                    {
                        Game1.dialogueUp = false;
                        Game1.player.CanMove = true;
                    }
                    this.Out($"answered {args[1]} ({(after == null ? "no question" : "ok")})");
                    break;
                }
            case "kick":
                {
                    var t = new Vector2(int.Parse(args[1]), int.Parse(args[2]));
                    var c = (Chest)Game1.currentLocation.objects[t];
                    this.Out($"kick {c.TryMoveToSafePosition(1)} now at {c.TileLocation}");
                    break;
                }
            case "pickup":
                {
                    var t = new Vector2(int.Parse(args[1]), int.Parse(args[2]));
                    Game1.currentLocation.objects.Remove(t);
                    break;
                }
            case "lang":
                LocalizedContentManager.CurrentLanguageCode = Enum.Parse<LocalizedContentManager.LanguageCode>(args[1]);
                this.Out($"lang={LocalizedContentManager.CurrentLanguageCode} font={Game1.smallFont?.GetHashCode()}");
                break;
            case "where": this.Out($"{Game1.currentLocation.NameOrUniqueName} {Game1.player.TilePoint} t={Game1.timeOfDay} menu={Game1.activeClickableMenu?.GetType().Name}"); break;
            case "tomorrow": Game1.weatherForTomorrow = args[1]; break;
            case "money": Game1.player.Money += int.Parse(args[1]); break;
            case "time": Game1.timeOfDay = int.Parse(args[1]); break;
            case "item": Game1.player.addItemToInventory(ItemRegistry.Create(args[1], args.Length > 2 ? int.Parse(args[2]) : 1, args.Length > 3 ? int.Parse(args[3]) : 0)); break;
            case "debug": Game1.game1.parseDebugInput(string.Join(' ', args.Skip(1)), this.Monitor.GetType() == null ? null! : new Logger(this.Monitor)); break;
            default: throw new Exception("unknown fixture " + args.FirstOrDefault());
        }
        this.Monitor.Log("TestKit: done " + string.Join(' ', args), LogLevel.Info);
    }

    private sealed class Logger : StardewValley.Logging.IGameLogger
    {
        private readonly IMonitor m;
        public Logger(IMonitor m) => this.m = m;
        public void Verbose(string message) => this.m.Log(message, LogLevel.Trace);
        public void Debug(string message) => this.m.Log(message, LogLevel.Debug);
        public void Info(string message) => this.m.Log(message, LogLevel.Info);
        public void Warn(string message) => this.m.Log(message, LogLevel.Warn);
        public void Error(string message, Exception? exception = null) => this.m.Log(message + exception, LogLevel.Error);
    }

    private static Vector2 FreeTile(GameLocation loc, Point near, int skip = 0)
    {
        for (int r = 1; r < 15; r++)
            for (int dx = -r; dx <= r; dx++)
                for (int dy = -r; dy <= r; dy++)
                {
                    if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != r) continue;
                    var v = new Vector2(near.X + dx, near.Y + dy);
                    if (loc.CanItemBePlacedHere(v) && !loc.objects.ContainsKey(v) && loc.isTilePassable(v) && skip-- <= 0)
                        return v;
                }
        throw new Exception("no free tile");
    }

    private void Animals()
    {
        Farm farm = Game1.getFarm();
        var log = new Logger(this.Monitor);
        foreach (string cmd in new[] { "forcebuild Coop 52 20", "forcebuild Barn 40 18", "forcebuild Silo 49 15", "fab" })
            Game1.game1.parseDebugInput(cmd, log);
        foreach (string kind in new[] { "White Chicken", "Brown Chicken", "White Cow" })
            Game1.game1.parseDebugInput("animal " + kind, log);
        farm.piecesOfHay.Value = 20;
        foreach (var b in farm.buildings)
        {
            if (b.GetIndoors() is not AnimalHouse house) continue;
            b.animalDoorOpen.Value = true;
            foreach (var a in house.animals.Values.ToList())
            {
                a.age.Value = a.GetAnimalData()?.DaysToMature ?? 0;
                if (a.type.Value.Contains("Cow")) { a.currentProduce.Value = "184"; }
            }
            if (b.buildingType.Value == "Coop")
            {
                // Eggs on the floor, as chickens leave them overnight.
                Point door = new(3, 3);
                for (int i = 0; i < 2; i++)
                {
                    var tile = FreeTile(house, new Point(6 + i, 5));
                    var egg = (SObject)ItemRegistry.Create("(O)176");
                    egg.IsSpawnedObject = true;
                    house.objects.Add(tile, egg);
                }
                var grabber = (SObject)ItemRegistry.Create("(BC)165");
                var gt = FreeTile(house, new Point(9, 4));
                grabber.heldObject.Value = new Chest();
                ((Chest)grabber.heldObject.Value).addItem(ItemRegistry.Create("(O)176", 1));
                house.objects.Add(gt, grabber);
                // One chicken outside on the farm.
                var hen = house.animals.Values.First();
                house.animals.Remove(hen.myID.Value);
                hen.Position = new Vector2(b.tileX.Value + 1, b.tileY.Value + 5) * 64f;
                farm.animals.Add(hen.myID.Value, hen);
                this.Monitor.Log($"Coop: eggs placed, grabber {gt}, {hen.displayName} outside at {hen.TilePoint}", LogLevel.Info);
            }
        }
    }

    private string outText = "";
    private void Out(string text) => this.outText += "\n" + text;

    private void Storage()
    {
        Farm farm = Game1.getFarm();
        FarmHouse home = Utility.getHomeOfFarmer(Game1.player);
        if (Game1.player.HouseUpgradeLevel < 1)
        {
            home.moveObjectsForHouseUpgrade(1);
            home.setMapForUpgradeLevel(1);
            Game1.player.HouseUpgradeLevel = 1;
            Game1.addNewFarmBuildingMaps();
            home.ReadWallpaperAndFloorTileData();
            home.RefreshFloorObjectNeighbors();
        }
        Point door = farm.GetMainFarmHouseEntry();
        Point porch = new(door.X + 4, door.Y + 3);

        var farmChest = new Chest(true, FreeTile(farm, porch));
        farmChest.addItem(ItemRegistry.Create("(O)378", 30));          // Copper Ore
        farmChest.addItem(ItemRegistry.Create("(O)24", 3, 0));         // Parsnip normal
        farmChest.addItem(ItemRegistry.Create("(O)24", 2, 2));         // Parsnip gold
        farm.objects.Add(farmChest.TileLocation, farmChest);

        var junimo = new Chest(true, FreeTile(farm, porch, 1), "256");
        farm.objects.Add(junimo.TileLocation, junimo);
        var global = Game1.player.team.GetOrCreateGlobalInventory("JunimoChests");
        global.Add(ItemRegistry.Create("(O)334", 4));                  // Copper Bar
        global.Add(ItemRegistry.Create("(O)388", 50));                 // Wood

        var keg = (SObject)ItemRegistry.Create("(BC)12");
        keg.TileLocation = FreeTile(farm, porch, 2);
        keg.heldObject.Value = (SObject)ItemRegistry.Create("(O)346"); // Beer
        keg.readyForHarvest.Value = true;
        keg.MinutesUntilReady = 0;
        farm.objects.Add(keg.TileLocation, keg);

        Point bed = home.GetPlayerBedSpot();
        var houseChest = new Chest(true, FreeTile(home, new Point(bed.X + 3, bed.Y)));
        houseChest.addItem(ItemRegistry.Create("(O)378", 12));         // Copper Ore
        houseChest.addItem(ItemRegistry.Create("(O)18", 2));           // Daffodil
        home.objects.Add(houseChest.TileLocation, houseChest);

        home.fridge.Value.addItem(ItemRegistry.Create("(O)176", 6));   // Egg
        this.Monitor.Log($"Storage: farm chest {farmChest.TileLocation}, junimo {junimo.TileLocation}, keg {keg.TileLocation}, house chest {houseChest.TileLocation}, fridge {home.GetFridgePosition()}", LogLevel.Info);
    }
}
