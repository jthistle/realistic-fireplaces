/**
 * Realistic Fireplaces, a mod for Stardew Valley.
 *
 * MIT licensed to the extent possible under law. You should have
 * received a copy of the license with this software, if not
 * please get in contact. 
 * 
 * Direct complaints, compliments and hate mail to:
 *   - https://github.com/jthistle
 *   - discord @jthistle
 *   - https://jamesthistlewood.co.uk
 */


using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Netcode;

using StardewValley;
using StardewValley.Objects;
using StardewValley.ItemTypeDefinitions;
using StardewValley.Extensions;
using StardewValley.Locations;

using StardewModdingAPI;
using HarmonyLib;
using StardewModdingAPI.Events;


namespace RealisticFireplaces
{
    internal class Cfg
    {
        public static readonly String dataKey_time = "jumb0t.realisticfireplaces/TurnOnTime";
        public static readonly String dataKey_isEmbers = "jumb0t.realisticfireplaces/IsEmbers";

        public static readonly Color emberColor = new Color(255 - 88, 255 - 19, 255 - 0);
        public static readonly uint timeUntilEmbers = 3*60;

        public static uint calculateTimestamp()
        {
            var hours = (int)(Game1.timeOfDay / 100);
            var mins  = Game1.timeOfDay % 100;
            var timestamp = (uint)(Game1.stats.DaysPlayed * 24*60 + hours * 60 + mins);
            // Monitor.Log(string.Format("Hrs {0} Mins {1} Days {2} Timestamp {3}", hours, mins, Game1.stats.DaysPlayed, timestamp), LogLevel.Info);
            return timestamp;
        }
    }

    internal sealed class ModEntry : Mod
    {
        public override void Entry(IModHelper helper)
        {
            // Load resources
            var emberSprites = Helper.ModContent.Load<Texture2D>("assets/embersheet.png");
            
            // Event handlers
            helper.Events.Player.Warped += this.OnPlayerWarped;

            var harmony = new Harmony(this.ModManifest.UniqueID);
            ObjectPatches.Initialize(Monitor, emberSprites);

            // Patch for activating the fireplace
            harmony.Patch(
               original: AccessTools.Method(typeof(StardewValley.Objects.Furniture), nameof(StardewValley.Objects.Furniture.setFireplace)),
               postfix: new HarmonyMethod(typeof(ObjectPatches), nameof(ObjectPatches.SetFireplace_Postfix))
            );

            // Patch for drawing the fireplace flames
            var drawMethod = AccessTools.Method(
                typeof(StardewValley.Objects.Furniture),
                "draw",
                new Type[]
                {
                    typeof(SpriteBatch),
                    typeof(int),
                    typeof(int),
                    typeof(float)
                }
            );
            harmony.Patch(
               original: drawMethod, 
               prefix: new HarmonyMethod(typeof(ObjectPatches), nameof(ObjectPatches.Draw_Prefix))
            );
        }
        
        private void OnPlayerLeftHouse(GameLocation farmHouse)
        {
            foreach (var item in farmHouse.furniture)
            {
                if (item.furniture_type.Value != 14 || !item.IsOn)
                {
                    // Only consider fireplaces which are on
                    continue;
                }
                
                if (item.modData.ContainsKey(Cfg.dataKey_isEmbers) && item.modData[Cfg.dataKey_isEmbers] == "1")
                {
                    // Fire already burned out, continue
                    continue;
                }

                // Set the "turn on" time to the time at which the house was left
                // This also refreshes the timer if the fire was not burned out when the house
                // was reentered
                item.modData[Cfg.dataKey_time] = Cfg.calculateTimestamp().ToString();
                Monitor.Log($"Set timeOn for fireplace to {item.modData[Cfg.dataKey_time]}");
            }
        }

        private void OnPlayerEnteredHouse(GameLocation farmHouse)
        {
            // noop    
        }
        
        private void OnPlayerWarped(object? sender, WarpedEventArgs eventArgs)
        {
            if (eventArgs.OldLocation is FarmHouse)
            {
                OnPlayerLeftHouse(eventArgs.OldLocation);
                return;
            }

            if (eventArgs.NewLocation is FarmHouse)
            {
                OnPlayerEnteredHouse(eventArgs.NewLocation);
                return;
            }
            
        }
    }

    internal class ObjectPatches
    {
        private static IMonitor Monitor;
        private static Texture2D emberSprites;

        private static bool drawErrored = false;

        // call this method from your Entry class
        internal static void Initialize(IMonitor monitor, Texture2D emberSprites)
        {
            Monitor = monitor;
            ObjectPatches.emberSprites = emberSprites;

            Monitor.Log("Init patches");
        }
        

        internal static void SetFireplace_Postfix(Furniture __instance, bool playSound = true, bool broadcast = false)
        {
            Monitor.Log("SetFireplace called");
            
            if (playSound)
            {
                // this generally means the player activated the fireplace
                if (__instance.IsOn)
                {
                    __instance.modData[Cfg.dataKey_isEmbers] = "0";
                }
            }
            else
            {
                // this means either:
                // 1) The player has entered the farmhouse
                // 2) The fireplace has been picked up/placed
                // Only in case 1) can the fire be "on" (Object.IsOn)
                //
                // If the fire is on and the time passed is > threshold, turn the sprite to embers

                if (__instance.IsOn)
                {
                    if (__instance.modData.ContainsKey(Cfg.dataKey_isEmbers) && __instance.modData[Cfg.dataKey_isEmbers] == "1")
                    {
                        // Already embers, continue
                        return;
                    }
                    
                    if (!__instance.modData.ContainsKey(Cfg.dataKey_time))
                    {
                        return;
                    }

                    var timeOn = uint.Parse(__instance.modData[Cfg.dataKey_time]);

                    // Check if 3 hrs passed
                    if (Cfg.calculateTimestamp() - timeOn >= Cfg.timeUntilEmbers)
                    {
                        Monitor.Log("Enough time has passed - turning fire to embers");

                        __instance.modData[Cfg.dataKey_isEmbers] = "1"; 
                        
                        // Change the light source
                        // Copies logic from setFireplace
                        GameLocation location = __instance.Location;
                        Vector2 tileLocation = __instance.TileLocation;
                        if (location != null)
                        {
                            // remove old light source
                            location.removeLightSource(__instance.lightSource?.Id);

                            // changes - radius (1.0f from 2.5f) and color to orange
                            __instance.lightSource = new LightSource(
                                __instance.GenerateLightSourceId(tileLocation), 4,
                                // new Vector2(tileLocation.X * 64f + 32f, tileLocation.Y * 64f - 64f),
                                new Vector2(tileLocation.X * 64f + 64f, tileLocation.Y * 64f),
                                1.0f,
                                Cfg.emberColor,
                                LightSource.LightContext.None,
                                0L,
                                location.NameOrUniqueName
                            );
                            location.sharedLights.AddLight(__instance.lightSource.Clone());
                        }
                    }
                }
            }
        }
        
        internal static void Draw_Reimplementation(Furniture __instance, SpriteBatch spriteBatch, int x, int y, float alpha = 1f)
        {
            if (__instance.isTemporarilyInvisible)
            {
                return;
            }
            
            // Harmony
            var sourceIndexOffset__field = AccessTools.Field(typeof(Furniture), "sourceIndexOffset"); 
            var sourceIndexOffset = ((NetInt)sourceIndexOffset__field.GetValue(__instance)).Value;

            var drawPosition__field = AccessTools.Field(typeof(Furniture), "drawPosition"); 
            var drawPosition = ((NetVector2)drawPosition__field.GetValue(__instance)).Value;
            
            var boundingBox = __instance.boundingBox;
            var shakeTimer = __instance.shakeTimer;
            var flipped = __instance.flipped;
            
            Rectangle value = __instance.sourceRect.Value;
            value.X += value.Width * sourceIndexOffset;
            ParsedItemData dataOrErrorItem = ItemRegistry.GetDataOrErrorItem(__instance.QualifiedItemId);
            Texture2D texture = dataOrErrorItem.GetTexture();

            if (dataOrErrorItem.IsErrorItem)
            {
                value = dataOrErrorItem.GetSourceRect();
            }

            if (Furniture.isDrawingLocationFurniture)
            {
                Vector2 position = Game1.GlobalToLocal(Game1.viewport, drawPosition + ((shakeTimer > 0) ? new Vector2(Game1.random.Next(-1, 2), Game1.random.Next(-1, 2)) : Vector2.Zero));
                SpriteEffects effects = (flipped.Value ? SpriteEffects.FlipHorizontally : SpriteEffects.None);
                Color color = Color.White * alpha;
                spriteBatch.Draw(texture, position, value, color, 0f, Vector2.Zero, 4f, effects, (boundingBox.Value.Bottom - 8) / 10000f);
            }
            else
            {
                spriteBatch.Draw(texture, Game1.GlobalToLocal(Game1.viewport, new Vector2(x * 64 + ((shakeTimer > 0) ? Game1.random.Next(-1, 2) : 0), y * 64 - (value.Height * 4 - boundingBox.Height) + ((shakeTimer > 0) ? Game1.random.Next(-1, 2) : 0))), value, Color.White * alpha, 0f, Vector2.Zero, 4f, flipped.Value ? SpriteEffects.FlipHorizontally : SpriteEffects.None, (boundingBox.Value.Bottom - 8) / 10000f);
            }

            // This is where the fire sprite is drawn
            // We replace with embers
            Rectangle boundingBoxAt = __instance.GetBoundingBoxAt(x, y);

            var srcRect = new Rectangle((int)((0.25 * Game1.currentGameTime.TotalGameTime.TotalMilliseconds + (double)(x * 3047) + (double)(y * 88)) % 400.0 / 100.0) * 16, 0, 16, 9);
            spriteBatch.Draw(
                emberSprites,
                Game1.GlobalToLocal(Game1.viewport, new Vector2(boundingBox.Center.X - 32, boundingBox.Center.Y - 48)),
                srcRect,
                Color.White,
                0.0f,
                Vector2.Zero, 4f, SpriteEffects.None, (float)(boundingBoxAt.Bottom - 2) / 10000f
            );

            if (Game1.debugMode)
            {
                spriteBatch.DrawString(Game1.smallFont, __instance.QualifiedItemId, Game1.GlobalToLocal(Game1.viewport, drawPosition), Color.Yellow, 0f, Vector2.Zero, 1f, SpriteEffects.None, 1f);
            }
        }

        internal static bool Draw_Prefix(Furniture __instance, SpriteBatch spriteBatch, int x, int y, float alpha = 1f)
        {
            if (drawErrored)
            {
                return true;
            }

            if (__instance.furniture_type.Value != 14 || !__instance.IsOn)
            {
                return true;
            }

            var isEmbers = __instance.modData.ContainsKey(Cfg.dataKey_isEmbers) && __instance.modData[Cfg.dataKey_isEmbers] == "1";
            
            if (!isEmbers)
            {
                return true;
            }
            
            // Reimplement draw logic
            // sync with Furniture.draw
            // public override void draw(SpriteBatch spriteBatch, int x, int y, float alpha = 1f)
            try
            {
                Draw_Reimplementation(__instance, spriteBatch, x, y, alpha);
            }
            catch (Exception ex)
            {
                drawErrored = true;
                Monitor.Log("Encountered an error in draw reimplementation! Disabling drawing until restart.", LogLevel.Error);
                Monitor.Log(ex.Message, LogLevel.Error);
                return true;
            }

            return false;
        }
    }

} // namespace RealisticFireplaces
