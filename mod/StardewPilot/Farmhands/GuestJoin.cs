using System;
using System.Linq;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Menus;
using StardewValley.Network;

namespace StardewPilot.Farmhands;

internal sealed class GuestJoin(IModHelper helper, IMonitor monitor, FarmhandConfig config)
{
    private FarmhandMenu? menu;
    private DateTime deadline;
    private bool pickedSlot;
    private bool finished;
    private Options? mutedOptions;
    public bool Failed { get; private set; }

    public void Tick(DateTime now)
    {
        if (!config.AutoJoin)
            return;

        if (Game1.options is { } options && options != this.mutedOptions)
        {
            options.pauseWhenOutOfFocus = false;
            options.soundVolumeLevel = options.musicVolumeLevel = options.ambientVolumeLevel = options.footstepVolumeLevel = 0;
            Game1.initializeVolumeLevels();
            this.mutedOptions = options;
        }
        if (this.finished)
            return;

        try
        {
            if (this.menu == null)
            {
                if (Game1.activeClickableMenu is not TitleMenu { titleInPosition: true } || TitleMenu.subMenu != null)
                    return;
                // Same connection path as the game's LAN join command.
                var multiplayer = helper.Reflection.GetField<Multiplayer>(typeof(Game1), "multiplayer").GetValue();
                this.menu = new FarmhandMenu(multiplayer.InitClient(new LidgrenClient(config.Host.Trim())));
                TitleMenu.subMenu = this.menu;
                this.deadline = now.AddSeconds(60);
                monitor.Log(I18n.Get("farmhand.connecting", new { host = config.Host }), LogLevel.Info);
                return;
            }
            if (Game1.activeClickableMenu is CharacterCustomization { source: CharacterCustomization.Source.NewFarmhand } setup && this.pickedSlot)
            {
                // Stardew 1.6.15 has no public submit method. Keep the game's normal OK path and original appearance.
                helper.Reflection.GetField<TextBox>(setup, "nameBox").GetValue().Text = "Helper";
                helper.Reflection.GetField<TextBox>(setup, "favThingBox").GetValue().Text = I18n.Get("farmhand.favorite");
                Game1.player.Name = "Helper";
                Game1.player.farmName.Value = Game1.MasterPlayer.farmName.Value;
                Game1.player.favoriteThing.Value = I18n.Get("farmhand.favorite");
                helper.Reflection.GetMethod(setup, "optionButtonClick").Invoke("OK");
                if (!Game1.player.isCustomized.Value)
                    throw new InvalidOperationException();
            }
            if (this.pickedSlot && Game1.client?.readyToPlay == true && Game1.player.isCustomized.Value)
            {
                this.finished = true;
                this.menu = null;
                return;
            }
            if (this.menu.client.timedOut || this.menu.client.connectionMessage != null || now >= this.deadline
                || (!this.pickedSlot && TitleMenu.subMenu != this.menu))
            {
                this.Fail("farmhand.join-failed");
                return;
            }
            if (this.pickedSlot || this.menu.gettingFarmhands)
                return;

            var slots = this.menu.MenuSlots.OfType<FarmhandMenu.FarmhandSlot>().ToArray();
            int index = FarmhandSlots.Choose(slots.Select(slot => new FarmhandSlot(slot.Farmer.Name,
                slot.Farmer.isCustomized.Value, slot.BelongsToAnotherPlayer(), !string.IsNullOrEmpty(slot.Farmer.userID.Value))).ToArray(), config.Farmer);
            if (index < 0)
            {
                this.Fail("farmhand.no-cabin");
                return;
            }
            this.pickedSlot = true;
            slots[index].Activate();
        }
        catch (Exception ex)
        {
            monitor.Log(ex.GetType().Name, LogLevel.Trace);
            this.Fail("farmhand.join-failed");
        }
    }

    private void Fail(string key)
    {
        this.finished = this.Failed = true;
        if (this.menu != null && TitleMenu.subMenu == this.menu)
            TitleMenu.subMenu = null;
        this.menu = null;
        monitor.Log(I18n.Get(key), LogLevel.Warn);
    }
}
