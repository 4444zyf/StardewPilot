using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using StardewPilot.Memory;
using StardewValley;
using StardewValley.Menus;

namespace StardewPilot.Guide;

internal sealed class CampaignBoardMenu : IClickableMenu
{
    private readonly CampaignView[] campaigns;
    private int scroll;
    private int maxScroll;

    public CampaignBoardMenu(CampaignView[] campaigns, Action returnToChat)
    {
        this.campaigns = campaigns;
        this.exitFunction = () => returnToChat();
        this.Layout();
    }

    private void Layout()
    {
        this.width = Math.Min(840, Game1.uiViewport.Width - 48);
        this.height = Math.Min(650, Game1.uiViewport.Height - 48);
        this.xPositionOnScreen = (Game1.uiViewport.Width - this.width) / 2;
        this.yPositionOnScreen = (Game1.uiViewport.Height - this.height) / 2;
        this.initializeUpperRightCloseButton();
        this.upperRightCloseButton.myID = upperRightCloseButton_ID;
        this.populateClickableComponentList();
        if (Game1.options.SnappyMenus)
            this.snapToDefaultClickableComponent();
    }

    public override void snapToDefaultClickableComponent()
    {
        this.currentlySnappedComponent = this.upperRightCloseButton;
        this.snapCursorToCurrentSnappedComponent();
    }

    public override void gameWindowSizeChanged(Rectangle oldBounds, Rectangle newBounds) => this.Layout();

    public override void receiveScrollWheelAction(int direction)
    {
        this.scroll = Math.Clamp(this.scroll + (direction < 0 ? 3 : -3), 0, this.maxScroll);
    }

    public override void receiveKeyPress(Keys key)
    {
        if (key == Keys.Up || Game1.options.doesInputListContain(Game1.options.moveUpButton, key))
            this.receiveScrollWheelAction(1);
        else if (key == Keys.Down || Game1.options.doesInputListContain(Game1.options.moveDownButton, key))
            this.receiveScrollWheelAction(-1);
        else
            base.receiveKeyPress(key);
    }

    public override void draw(SpriteBatch b)
    {
        b.Draw(Game1.fadeToBlackRect, new Rectangle(0, 0, Game1.uiViewport.Width, Game1.uiViewport.Height), Color.Black * 0.45f);
        drawTextureBox(b, this.xPositionOnScreen, this.yPositionOnScreen, this.width, this.height, Color.White);
        int left = this.xPositionOnScreen + 32;
        int y = this.yPositionOnScreen + 24;
        int textWidth = Math.Max(32, this.width - 70);
        SpriteFont font = Game1.smallFont;
        int lineHeight = Math.Max(24, font.LineSpacing);
        b.DrawString(font, I18n.Get("campaign.board"), new Vector2(left, y), Game1.textColor);
        y += lineHeight + 12;

        var rows = new List<(string Text, Color Color, double? Bar)>();
        void Text(string text, Color color)
        {
            foreach (string line in Game1.parseText(text, font, textWidth).Split('\n'))
                rows.Add((line, color, null));
        }

        if (this.campaigns.Length == 0)
            Text(I18n.Get("campaign.board-empty"), Color.DimGray);
        foreach (CampaignView campaign in this.campaigns)
        {
            Text(campaign.Leads ? I18n.Get("campaign.lead", new { summary = campaign.Summary }) : campaign.Summary, Game1.textColor);
            rows.Add(("", Color.ForestGreen, campaign.Progress));
            foreach (string step in campaign.NextSteps)
                Text("• " + step, Game1.textColor);
            foreach (string closing in campaign.ClosesSoon)
                Text("• " + closing, Color.Maroon);
            rows.Add(("", Color.Transparent, null));
        }

        int bottom = this.yPositionOnScreen + this.height - 18;
        string footer = Game1.parseText(I18n.Get("campaign.scroll"), font, textWidth);
        int footerHeight = (int)Math.Ceiling(font.MeasureString(footer).Y);
        int visible = Math.Max(1, (bottom - y) / lineHeight);
        if (rows.Count > visible)
            visible = Math.Max(1, (bottom - footerHeight - 6 - y) / lineHeight);
        this.maxScroll = Math.Max(0, rows.Count - visible);
        this.scroll = Math.Min(this.scroll, this.maxScroll);
        for (int i = this.scroll; i < Math.Min(rows.Count, this.scroll + visible); i++, y += lineHeight)
        {
            var row = rows[i];
            if (row.Bar is double progress)
            {
                b.Draw(Game1.staminaRect, new Rectangle(left, y + 6, textWidth, 12), Color.SaddleBrown * 0.35f);
                b.Draw(Game1.staminaRect, new Rectangle(left, y + 6, (int)(textWidth * progress), 12), row.Color);
            }
            else
                b.DrawString(font, row.Text, new Vector2(left, y), row.Color);
        }
        if (this.maxScroll > 0)
            b.DrawString(font, footer, new Vector2(left, bottom - footerHeight), Color.DimGray);
        base.draw(b);
        this.drawMouse(b);
    }
}
