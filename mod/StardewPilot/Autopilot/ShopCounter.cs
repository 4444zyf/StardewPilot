using System;

namespace StardewPilot.Autopilot;

internal static class ShopCounter
{
    /// <summary>Finds the first counter for a shop and the tile where its customer stands.</summary>
    public static (int X, int Y, int StandX, int StandY)? Find(
        string shopId, int width, int height, Func<int, int, string[]> actionAt)
    {
        for (int x = 0; x < width; x++)
        {
            for (int y = 0; y < height; y++)
            {
                string[] action = actionAt(x, y);
                if (action.Length == 0 || !shopId.Equals(ShopId(action), StringComparison.OrdinalIgnoreCase))
                    continue;
                return (action[0] == "OpenShop" && action.Length > 2 ? action[2] : "down") switch
                {
                    "up" => (x, y, x, y - 1),
                    "left" => (x, y, x - 1, y),
                    "right" => (x, y, x + 1, y),
                    _ => (x, y, x, y + 1),
                };
            }
        }
        return null;
    }

    // The vanilla Saloon and several other shops still use dedicated game actions.
    private static string? ShopId(string[] action) => action[0] switch
    {
        "OpenShop" when action.Length > 1 => action[1],
        "Buy" when action.Length > 1 && action[1] == "General" => "SeedShop",
        "Buy" when action.Length > 1 && action[1] == "Fish" => "FishShop",
        "JojaShop" => "Joja",
        "HospitalShop" => "Hospital",
        "Saloon" => "Saloon",
        "AnimalShop" => "AnimalShop",
        "Carpenter" => "Carpenter",
        "Blacksmith" => "Blacksmith",
        _ => null,
    };
}
