using System;
using System.Collections.Generic;
using Hkmp.Game.Client.Skin.Design.Dashes;

namespace Hkmp.Game.Client.Skin.Design;

/// <summary>
/// The built-in skins.
/// </summary>
internal static class SkinDesigns {
    private static readonly Paint White = new(255, 255, 255), Ink = new(22, 20, 30);

    /// <summary>
    /// All built-in skins by name.
    /// </summary>
    public static readonly IReadOnlyList<(string Name, SkinDesign Design)> All = [
        ("Ember", GetEmber()),
        ("Frostbite", GetFrostbite()),
        ("Sporeling", GetSporeling()),
        ("Mossling", GetMossling()),
        ("Foxfire", GetFoxfire()),
        ("Shadeborn", GetShadeborn()),
        ("Gilded", GetGilded()),
        ("Stargazer", GetStargazer()),
        ("Honeyguard", GetHoneyguard()),
        ("Waxwick", GetWaxwick()),
        ("Needle", GetNeedle()),
        ("Thornrose", GetThornrose())
    ];

    private static float Sin(double value) => (float) System.Math.Sin(value);

    /// <summary>
    /// Get a value from 0 to 1 that changes smoothly between two borders.
    /// </summary>
    private static float Step(float from, float to, float value) {
        var t = System.Math.Max(0f, System.Math.Min(1f, (value - from) / (to - from)));
        return t * t * (3f - 2f * t);
    }

    /// <summary>
    /// Draw something for the left and the right side. The one that is farther away comes first.
    /// </summary>
    private static void Sides(HeadCanvas canvas, bool isNearFirst, Action<float> draw) {
        var first = isNearFirst ? -canvas.FarSide : canvas.FarSide;
        draw.Invoke(first);
        draw.Invoke(-first);
    }

    private static SkinDesign GetEmber() {
        Paint dark = new(70, 14, 20), red = new(176, 30, 34), orange = new(255, 140, 40), yellow = new(255, 224, 110);
        return new SkinDesign {
            Dash = EmberDash.Get(),
            HeadTop = new Paint(120, 26, 30), HeadBottom = new Paint(250, 236, 226),
            EyeEdge = new Paint(255, 96, 20), EyeMiddle = yellow, EyeGlow = 4f, Lid = 0.2f, LidSlope = 0.45f,
            Cloak = (distance, angle) => {
                var flame = 1.35f + 0.2f * Sin(angle * 9) + 0.12f * Sin(angle * 17 + 1);
                return dark.Mix(red, Step(0.1f, 0.9f, distance)).Mix(orange, Step(flame, flame + 0.12f, distance))
                    .Mix(yellow, Step(flame + 0.45f, flame + 0.6f, distance));
            },
            Nail = new Paint(120, 96, 100), Slash = new Paint(255, 176, 96),
            Draw = canvas => {
                Sides(canvas, true, s => {
                    canvas.Behind(new Paint(120, 18, 24), orange,
                        s * 0.2f, 0.7f, 0f, s * 0.95f, 0.45f, 0f, s * 1.25f, 1.05f, 0f, s * 1.12f, 1.5f, 0f, s * 1.3f, 2.1f, 20f,
                        s * 0.85f, 1.75f, 0f, s * 0.72f, 1.35f, 0f);
                });
                canvas.Behind(red, yellow,
                    -0.4f, 0.7f, -0.1f, -0.42f, 1.1f, -0.1f, -0.18f, 1.25f, -0.1f, 0.06f, 1.75f, 19.9f, 0.2f, 1.2f, -0.1f, 0.42f, 1.05f, -0.1f, 0.4f, 0.7f, -0.1f);
                Sides(canvas, false, s => {
                    canvas.Detail(yellow, s * 0.92f, 1.0f, 0.1f, s * 1.1f, 1.15f, 0.1f, s * 1.0f, 1.45f, 0.1f, s * 1.12f, 1.8f, 20.1f, s * 0.9f, 1.5f, 0.1f);
                    canvas.Face(dark, s * 0.36f, -0.5f, 20.85f, s * 0.5f, -0.52f, 20.8f, s * 0.46f, -0.9f, 20.7f);
                });
                canvas.Detail(yellow, -0.12f, 0.95f, 0f, 0.05f, 1.4f, 20f, 0.14f, 0.95f, 0f);
                canvas.Face(orange, 0f, 0.62f, 20.9f, 0.13f, 0.36f, 20.95f, 0f, 0.1f, 21f, -0.13f, 0.36f, 20.95f);
            }
        };
    }

    private static SkinDesign GetFrostbite() {
        Paint deep = new(38, 74, 140), ice = new(120, 196, 240), snow = new(240, 250, 255);
        return new SkinDesign {
            Dash = FrostbiteDash.Get(),
            HeadTop = new Paint(172, 218, 246), HeadBottom = snow,
            EyeEdge = new Paint(30, 120, 230), EyeMiddle = new Paint(190, 250, 255), EyeGlow = 4f, Lid = 0.12f, LidSlope = 0.2f,
            Cloak = (distance, angle) => {
                var edge = 1.5f + 0.16f * System.Math.Abs(Sin(angle * 7));
                return distance < 0.42f ? snow.Scale(1.25f) : deep.Mix(ice, Step(0.5f, 1.7f, distance)).Mix(snow.Scale(1.2f), Step(edge, edge + 0.08f, distance));
            },
            Nail = new Paint(150, 206, 236), Slash = new Paint(170, 226, 255),
            Draw = canvas => {
                Sides(canvas, true, s => {
                    canvas.Behind(ice, White, s * 0.35f, 0.6f, 20f, s * 0.95f, 0.45f, 20f, s * 1.12f, 1.35f, 20f, s * 1.02f, 2.1f, 20f, s * 0.62f, 1.3f, 20f);
                    canvas.Behind(ice.Scale(0.8f), snow, s * 0.75f, 0.2f, 20f, s * 0.9f, 0.7f, 20f, s * 1.5f, 1.15f, 20f, s * 1.1f, 0.35f, 20f);
                });
                canvas.Behind(ice.Scale(0.9f), White, -0.3f, 0.7f, 20f, -0.32f, 1.15f, 20f, 0f, 1.7f, 20f, 0.32f, 1.15f, 20f, 0.3f, 0.7f, 20f);
                Sides(canvas, false, s => {
                    canvas.Detail(snow, s * 0.78f, 1.0f, 20f, s * 0.92f, 1.25f, 20f, s * 0.99f, 1.9f, 20f, s * 0.76f, 1.35f, 20f);
                    canvas.Face(new Paint(130, 200, 244), s * 0.5f, 0.95f, 20.4f, s * 0.2f, 0.95f, 20.6f, s * 0.36f, 0.42f, 20.85f);
                    canvas.Face(new Paint(130, 200, 244), s * 0.62f, -0.5f, 20.7f, s * 0.78f, -0.4f, 20.6f, s * 0.8f, -0.62f, 20.5f);
                });
                canvas.Face(new Paint(90, 170, 236), 0f, 1f, 20.6f, 0.16f, 0.55f, 20.85f, 0f, 0.12f, 21f, -0.16f, 0.55f, 20.85f);
            }
        };
    }

    private static SkinDesign GetSporeling() {
        Paint cap = new(206, 74, 92), capDark = new(146, 40, 72), cream = new(252, 238, 214), teal = new(70, 150, 140);
        return new SkinDesign {
            Dash = SporelingDash.Get(),
            HeadTop = new Paint(246, 226, 204), HeadBottom = new Paint(255, 248, 238),
            EyeEdge = new Paint(30, 22, 34), EyeMiddle = new Paint(96, 62, 92),
            Cloak = (distance, angle) => {
                float x = angle * distance * 2.2f, spotX = x - (float) System.Math.Round(x), spotY = distance * 2f - (float) System.Math.Round(distance * 2f);
                return (spotX * spotX + spotY * spotY < 0.05f ? cream : teal.Mix(new Paint(40, 92, 104), Step(0.4f, 1.8f, distance)));
            },
            Nail = new Paint(196, 176, 150), Slash = new Paint(206, 255, 226),
            Draw = canvas => {
                canvas.Front(capDark, cap,
                    0f, 0.36f, 0.95f, -0.85f, 0.32f, 0.6f, -1.42f, 0.3f, 0f, -1.4f, 0.75f, 0f, -0.95f, 1.45f, 0f, 0f, 1.85f, 0f,
                    0.95f, 1.45f, 0f, 1.4f, 0.75f, 0f, 1.42f, 0.3f, 0f, 0.85f, 0.32f, 0.6f);
                void Spot(float x, float y, float z, float size) => canvas.Detail(cream,
                    x - size, y, z, x - 0.7f * size, y + 0.65f * size, z, x, y + 0.9f * size, z, x + 0.7f * size, y + 0.65f * size, z,
                    x + size, y, z, x + 0.7f * size, y - 0.65f * size, z, x, y - 0.9f * size, z, x - 0.7f * size, y - 0.65f * size, z);
                Spot(0.05f, 1.2f, 0.45f, 0.3f);
                Sides(canvas, false, s => {
                    Spot(s * 0.75f, 0.78f, 0.3f, 0.2f);
                    Spot(s * 0.5f, 1.52f, 0f, 0.13f);
                    Spot(s * 1.12f, 0.95f, -0.1f, 0.12f);
                    canvas.Face(new Paint(255, 176, 170), s * 0.5f, -0.5f, 0.8f, s * 0.66f, -0.44f, 0.7f, s * 0.8f, -0.52f, 0.6f, s * 0.66f, -0.62f, 0.7f);
                });
            }
        };
    }

    private static SkinDesign GetMossling() {
        Paint dark = new(34, 78, 44), green = new(84, 152, 62), light = new(176, 214, 96);
        return new SkinDesign {
            Dash = MosslingDash.Get(),
            HeadTop = new Paint(150, 196, 110), HeadBottom = new Paint(246, 250, 226),
            EyeEdge = new Paint(54, 36, 14), EyeMiddle = new Paint(255, 176, 50), Lid = 0.05f, LidSlope = -0.25f,
            Cloak = (distance, angle) => {
                var row = distance * 3.2f;
                var leaf = System.Math.Abs(Sin(angle * 5 + System.Math.Floor(row) * 1.57));
                var part = row - (float) System.Math.Floor(row) - 0.35f * leaf;
                return dark.Mix(green, Step(0f, 0.65f, part + 0.2f)).Mix(light, Step(0.5f, 0.75f, part));
            },
            Nail = new Paint(150, 122, 86), Slash = new Paint(206, 255, 160),
            Draw = canvas => {
                Sides(canvas, true, s => {
                    canvas.Behind(dark, light, s * 0.3f, 0.65f, 0f, s * 0.75f, 0.5f, 0f, s * 1.38f, 1.0f, 0f, s * 1.36f, 1.5f, 0f, s * 1.1f, 2.1f, 20f,
                        s * 0.72f, 1.75f, 0f, s * 0.55f, 1.2f, 0f);
                    canvas.Behind(dark, green, s * 0.6f, 0.5f, 0f, s * 1.0f, 0.2f, 0f, s * 1.6f, 0.75f, 20f, s * 1.05f, 0.85f, 0f);
                });
                canvas.Front(green, light, -0.95f, 0.34f, 0.2f, -0.75f, 0.85f, 0f, 0f, 1.08f, 0f, 0.75f, 0.85f, 0f, 0.95f, 0.34f, 0.2f,
                    0.62f, 0.5f, 0.7f, 0.42f, 0.28f, 20.85f, 0.16f, 0.55f, 0.95f, -0.08f, 0.2f, 20.98f, -0.3f, 0.55f, 0.9f, -0.6f, 0.3f, 20.75f);
                Sides(canvas, false, s => {
                    canvas.Detail(dark, s * 0.62f, 0.95f, 20f, s * 1.02f, 1.35f, 0f, s * 1.1f, 1.95f, 20f, s * 0.92f, 1.4f, 0f);
                    canvas.Face(new Paint(176, 206, 120), s * 0.6f, -0.48f, 0.7f, s * 0.75f, -0.42f, 0.6f, s * 0.78f, -0.58f, 0.6f, s * 0.64f, -0.62f, 0.7f);
                });
                var x = canvas.IsBack ? 0.5f : 0.5f * -canvas.FarSide;
                for (var i = 0; i < 5; i++) {
                    float a = i * 1.2566f, px = x + 0.24f * Sin(a), py = 0.95f + 0.24f * Sin(a + 1.5708);
                    canvas.Detail(new Paint(255, 240, 250), px - 0.14f, py, 0.4f, px, py + 0.14f, 0.4f, px + 0.14f, py, 0.4f, px, py - 0.14f, 0.4f);
                }

                canvas.Detail(new Paint(255, 196, 60), x - 0.11f, 0.95f, 0.4f, x, 1.06f, 0.4f, x + 0.11f, 0.95f, 0.4f, x, 0.84f, 0.4f);
            }
        };
    }

    private static SkinDesign GetFoxfire() {
        Paint orange = new(232, 118, 40), deep = new(160, 60, 26), cream = new(255, 246, 232), blue = new(80, 170, 255);
        return new SkinDesign {
            Dash = FoxfireDash.Get(),
            HeadTop = new Paint(240, 128, 46), HeadBottom = cream,
            EyeEdge = new Paint(24, 70, 170), EyeMiddle = new Paint(150, 230, 255), EyeGlow = 3f, Lid = 0.18f, LidSlope = 0.3f,
            Cloak = (distance, angle) => {
                var edge = 1.45f + 0.12f * Sin(angle * 11);
                return distance < 0.45f ? blue.Scale(0.8f) : deep.Mix(orange, Step(0.4f, 1.1f, distance)).Mix(cream, Step(edge, edge + 0.1f, distance));
            },
            Nail = new Paint(150, 190, 230), Slash = new Paint(140, 206, 255),
            Draw = canvas => {
                Sides(canvas, true, s => {
                    canvas.Behind(orange, deep.Scale(0.35f), s * 0.12f, 0.7f, 0f, s * 0.98f, 0.35f, 0f, s * 1.22f, 1.1f, 0f, s * 1.12f, 1.95f, 20f, s * 0.5f, 1.35f, 0f);
                });
                Sides(canvas, false, s => {
                    if (!canvas.IsBack) {
                        canvas.Detail(cream, s * 0.45f, 0.95f, 20.1f, s * 0.92f, 0.78f, 20.1f, s * 1.02f, 1.1f, 0.1f, s * 1.0f, 1.5f, 20.1f, s * 0.62f, 1.22f, 0.1f);
                    }

                    canvas.Face(deep, s * 0.62f, -0.36f, 20.75f, s * 0.98f, -0.28f, 20.3f, s * 0.98f, -0.36f, 20.3f);
                    canvas.Face(deep, s * 0.6f, -0.55f, 20.75f, s * 0.95f, -0.6f, 20.3f, s * 0.95f, -0.68f, 20.3f);
                    canvas.Face(cream, s * 0.3f, 0.2f, 0.95f, s * 0.42f, 0.36f, 0.9f, s * 0.54f, 0.2f, 0.85f, s * 0.42f, 0.1f, 0.9f);
                });
                canvas.Face(cream, 0f, 0.9f, 20.7f, 0.14f, 0.2f, 0.98f, 0f, -0.2f, 1f, -0.14f, 0.2f, 0.98f);
                canvas.Face(Ink, -0.1f, -0.42f, 1f, 0.1f, -0.42f, 1f, 0f, -0.56f, 21f);
            }
        };
    }

    private static SkinDesign GetShadeborn() {
        Paint black = new(14, 10, 24), violet = new(96, 60, 170), pale = new(196, 170, 255);
        return new SkinDesign {
            Dash = ShadebornDash.Get(),
            HeadTop = new Paint(26, 20, 42), HeadBottom = new Paint(74, 54, 122),
            EyeEdge = new Paint(170, 130, 255), EyeMiddle = White, EyeGlow = 6f, Lid = 0.1f, LidSlope = 0.35f,
            Cloak = (distance, angle) => {
                var wisp = 0.5f + 0.5f * Sin(angle * 8 + distance * 3);
                return black.Scale(2.2f).Mix(violet, Step(0.5f, 1.7f, distance + 0.35f * wisp)).Mix(pale, Step(1.9f, 2.5f, distance + 0.35f * wisp));
            },
            Nail = new Paint(110, 84, 160), Slash = new Paint(190, 150, 255),
            Draw = canvas => {
                Sides(canvas, true, s => {
                    canvas.Behind(new Paint(30, 22, 50), pale, s * 0.4f, 0.65f, 0f, s * 0.92f, 0.4f, 0f, s * 1.5f, 0.9f, 0f, s * 1.42f, 1.55f, 0f, s * 0.82f, 2.05f, 20f,
                        s * 1.08f, 1.5f, 0f, s * 1.02f, 1.1f, 0f);
                    canvas.Behind(new Paint(30, 22, 50), violet, s * 0.1f, 0.75f, 0f, s * 0.55f, 0.7f, 0f, s * 0.62f, 1.1f, 0f, s * 0.36f, 1.55f, 20f, s * 0.36f, 1.1f, 0f);
                    canvas.Behind(new Paint(30, 22, 50), violet, s * 0.85f, 0.1f, 0f, s * 0.9f, -0.2f, 0f, s * 1.25f, -0.15f, 0f, s * 1.6f, 0.2f, 20f, s * 1.2f, 0.15f, 0f);
                });
                canvas.Face(pale, 0f, 0.75f, 20.8f, 0.07f, 0.35f, 20.95f, 0f, 0.05f, 21f, -0.07f, 0.35f, 20.95f);
                Sides(canvas, false, s => canvas.Face(violet.Mix(pale, 0.4f), s * 0.34f, -0.5f, 20.9f, s * 0.46f, -0.5f, 20.85f, s * 0.36f, -0.95f, 20.6f));
            }
        };
    }

    private static SkinDesign GetGilded() {
        Paint gold = new(244, 190, 66), shine = new(255, 240, 170), royal = new(86, 34, 120), ruby = new(226, 40, 70);
        return new SkinDesign {
            Dash = GildedDash.Get(),
            HeadTop = new Paint(255, 250, 236), HeadBottom = new Paint(244, 232, 210),
            EyeEdge = new Paint(60, 24, 84), EyeMiddle = new Paint(176, 110, 220), Lid = 0.15f, LidSlope = 0f,
            Cloak = (distance, angle) => distance < 0.45f ? new Paint(250, 246, 240).Scale(1.2f)
                : System.Math.Abs(distance - 1.35f) < 0.07f || distance > 1.72f ? gold.Scale(1.15f)
                : royal.Mix(new Paint(150, 60, 170), Step(0.5f, 1.6f, distance)),
            Nail = new Paint(246, 200, 90), Slash = new Paint(255, 232, 150),
            Draw = canvas => {
                canvas.Behind(gold.Scale(0.55f), gold.Scale(0.7f), -0.9f, 0.75f, 19.8f, -0.95f, 1.35f, 19.6f, -0.45f, 1.1f, 19.2f, 0f, 1.5f, 19f, 0.45f, 1.1f, 19.2f,
                    0.95f, 1.35f, 19.6f, 0.9f, 0.75f, 19.8f);
                canvas.Front(gold, shine,
                    0f, 0.5f, 0.85f, -0.6f, 0.56f, 0.6f, -0.98f, 0.66f, 20f, -1.2f, 1.75f, 20f, -0.82f, 1.15f, 20.45f, -0.55f, 1.85f, 20.65f, -0.3f, 1.12f, 20.8f,
                    0f, 2.0f, 20.85f, 0.3f, 1.12f, 20.8f, 0.55f, 1.85f, 20.65f, 0.82f, 1.15f, 20.45f, 1.2f, 1.75f, 20f, 0.98f, 0.66f, 20f, 0.6f, 0.56f, 0.6f);
                if (!canvas.IsBack) {
                    canvas.Detail(ruby, 0f, 0.65f, 0.9f, -0.15f, 0.84f, 0.9f, 0f, 1.03f, 0.9f, 0.15f, 0.84f, 0.9f);
                    canvas.Detail(new Paint(255, 170, 180), -0.04f, 0.86f, 0.92f, -0.02f, 0.95f, 0.92f, 0.03f, 0.9f, 0.92f);
                }

                Sides(canvas, false, s => {
                    canvas.Detail(new Paint(70, 150, 240), s * 0.6f, 0.72f, 0.65f, s * 0.5f, 0.85f, 0.65f, s * 0.6f, 0.98f, 0.65f, s * 0.7f, 0.85f, 0.65f);
                    canvas.Face(gold, s * 0.62f, -0.5f, 20.75f, s * 0.72f, -0.36f, 20.7f, s * 0.82f, -0.5f, 20.6f, s * 0.72f, -0.64f, 20.7f);
                });
            }
        };
    }

    private static SkinDesign GetStargazer() {
        Paint night = new(26, 28, 84), dusk = new(96, 60, 168), star = new(255, 246, 190), moon = new(255, 226, 130);
        return new SkinDesign {
            Dash = StargazerDash.Get(),
            HeadTop = new Paint(60, 62, 140), HeadBottom = new Paint(214, 216, 250),
            EyeEdge = new Paint(250, 200, 90), EyeMiddle = new Paint(255, 250, 220), EyeGlow = 3f, LidSlope = -0.15f, Lid = 0.05f,
            Cloak = (distance, angle) => {
                float x = angle * 4f, y = distance * 4.5f, cellX = (float) System.Math.Round(x), cellY = (float) System.Math.Round(y);
                var random = System.Math.Abs(Sin(cellX * 12.9898 + cellY * 78.233) * 43758.5453) % 1;
                float dx = (x - cellX) * distance / 4f, dy = (y - cellY) / 4.5f;
                var size = System.Math.Abs(dx) + System.Math.Abs(dy);
                return random > 0.45 && size < 0.055f + 0.04f * random ? star.Scale(1.4f) : night.Mix(dusk, Step(0.6f, 1.9f, distance));
            },
            Nail = new Paint(190, 190, 240), Slash = new Paint(206, 200, 255),
            Draw = canvas => {
                // A crescent that lies on its back
                canvas.Behind(moon, star,
                    0f, 0.8f, 0f, -0.75f, 0.85f, 0f, -1.25f, 1.35f, 0f, -1.12f, 2.05f, 20f, -0.82f, 1.55f, 0f, -0.35f, 1.28f, 0f,
                    0f, 1.22f, 0f, 0.35f, 1.28f, 0f, 0.82f, 1.55f, 0f, 1.12f, 2.05f, 20f, 1.25f, 1.35f, 0f, 0.75f, 0.85f, 0f);
                var points = new float[30];
                for (var i = 0; i < 10; i++) {
                    var size = i % 2 == 0 ? 0.34f : 0.15f;
                    points[i * 3] = size * Sin(i * 0.62832);
                    points[i * 3 + 1] = 1.72f + size * Sin(i * 0.62832 + 1.5708);
                    points[i * 3 + 2] = 20f;
                }

                canvas.Front(star, star, points);
                canvas.Face(star, 0f, 0.72f, 20.8f, 0.06f, 0.5f, 20.9f, 0.24f, 0.44f, 20.9f, 0.06f, 0.38f, 20.95f, 0f, 0.12f, 21f, -0.06f, 0.38f, 20.95f, -0.24f, 0.44f, 20.9f, -0.06f, 0.5f, 20.9f);
                Sides(canvas, false, s => canvas.Face(star, s * 0.66f, 0.28f, 20.7f, s * 0.72f, 0.2f, 20.7f, s * 0.66f, 0.12f, 20.7f, s * 0.6f, 0.2f, 20.7f));
            }
        };
    }

    private static SkinDesign GetHoneyguard() {
        Paint honey = new(250, 180, 40), brown = new(62, 36, 22), fluff = new(255, 236, 190);
        return new SkinDesign {
            Dash = HoneyguardDash.Get(),
            HeadTop = new Paint(250, 190, 60), HeadBottom = new Paint(255, 240, 200),
            EyeEdge = new Paint(40, 20, 14), EyeMiddle = new Paint(130, 64, 30), Lid = 0f,
            Cloak = (distance, angle) => distance < 0.5f ? fluff.Scale(1.2f)
                : (int) ((distance - 0.5f) / 0.27f) % 2 == 0 ? brown.Scale(1.3f) : honey.Scale(1.15f),
            Nail = new Paint(200, 150, 90), Slash = new Paint(255, 220, 120),
            Draw = canvas => {
                Sides(canvas, true, s => {
                    canvas.Behind(brown.Scale(1.4f), honey, s * 1.0f, 1.95f, 0f, s * 0.82f, 1.82f, 0f, s * 0.85f, 1.62f, 0f, s * 1.05f, 1.58f, 0f, s * 1.2f, 1.75f, 0f, s * 1.15f, 1.92f, 0f);
                    canvas.Behind(brown, brown.Scale(1.4f), s * 0.35f, 0.8f, 0f, s * 0.48f, 0.75f, 0f, s * 0.62f, 1.3f, 0f, s * 0.98f, 1.62f, 0f, s * 0.9f, 1.72f, 0f, s * 0.48f, 1.4f, 0f);
                });
                Sides(canvas, false, s => {
                    canvas.Detail(White, s * 0.95f, 1.84f, 0f, s * 1.0f, 1.9f, 0f, s * 1.05f, 1.84f, 0f, s * 1.0f, 1.79f, 0f);
                    canvas.Face(brown, s * 0.2f, 0.95f, 20.6f, s * 0.48f, 0.9f, 20.5f, s * 0.36f, 0.4f, 0.85f, s * 0.2f, 0.4f, 0.9f);
                    canvas.Face(new Paint(255, 170, 120), s * 0.52f, -0.52f, 0.8f, s * 0.66f, -0.45f, 0.7f, s * 0.8f, -0.52f, 0.6f, s * 0.66f, -0.6f, 0.7f);
                });
            }
        };
    }

    private static SkinDesign GetWaxwick() {
        Paint wax = new(255, 240, 206), shade = new(226, 186, 130), flame = new(255, 160, 40), core = new(255, 250, 200);
        return new SkinDesign {
            Dash = WaxwickDash.Get(),
            HeadTop = new Paint(255, 238, 204), HeadBottom = new Paint(236, 206, 160),
            EyeEdge = new Paint(220, 90, 20), EyeMiddle = new Paint(255, 220, 120), EyeGlow = 4f, Lid = 0.22f, LidSlope = -0.2f,
            Cloak = (distance, angle) => {
                var drip = 0.95f + 0.35f * System.Math.Abs(Sin(angle * 5)) + 0.15f * Sin(angle * 13);
                return distance < drip ? wax.Scale(1.15f) : new Paint(120, 58, 44).Mix(new Paint(66, 30, 34), Step(drip, 2.2f, distance));
            },
            Nail = new Paint(206, 160, 90), Slash = new Paint(255, 214, 140),
            Draw = canvas => {
                canvas.Behind(flame.Scale(0.9f), core, 0f, 1.25f, 0f, -0.26f, 1.45f, 0f, -0.2f, 1.75f, 0f, 0.02f, 2.15f, 20f, 0.22f, 1.75f, 0f, 0.26f, 1.45f, 0f);
                canvas.Behind(shade, wax, -0.42f, 0.7f, 20f, -0.4f, 1.22f, 0f, -0.1f, 1.36f, 0f, 0.15f, 1.28f, 0f, 0.4f, 1.34f, 0f, 0.42f, 0.7f, 20f);
                Sides(canvas, true, s => {
                    canvas.Behind(flame, core, s * 0.86f, 1.12f, 0f, s * 0.7f, 1.28f, 0f, s * 0.88f, 1.72f, 20f, s * 1.02f, 1.28f, 0f);
                    canvas.Behind(shade, wax, s * 0.6f, 0.4f, 20f, s * 0.62f, 1.1f, 0f, s * 0.86f, 1.2f, 0f, s * 1.1f, 1.08f, 0f, s * 1.12f, 0.2f, 20f);
                });
                canvas.Detail(core, 0f, 1.38f, 0f, -0.12f, 1.52f, 0f, 0.01f, 1.88f, 20f, 0.12f, 1.52f, 0f);
                canvas.Face(wax.Mix(White, 0.6f), -0.95f, 0.9f, 0.1f, 0f, 1.1f, 0.3f, 0.95f, 0.9f, 0.1f, 0.86f, 0.3f, 0.5f, 0.7f, 0.2f, 0.7f, 0.58f, 0.52f, 0.8f,
                    0.2f, 0.5f, 0.95f, 0.1f, 0.12f, 1f, -0.06f, 0.14f, 1f, -0.12f, 0.5f, 0.95f, -0.5f, 0.55f, 0.85f, -0.62f, 0.32f, 0.75f, -0.8f, 0.42f, 0.6f);
                canvas.Glow(flame, 0f, 1.65f, 0f, 1.1f, 0.35f);
            }
        };
    }

    private static SkinDesign GetNeedle() {
        Paint red = new(190, 34, 62), deep = new(104, 16, 48), pale = new(250, 244, 246);
        return new SkinDesign {
            Dash = NeedleDash.Get(),
            HeadTop = pale, HeadBottom = White,
            EyeEdge = new Paint(14, 10, 16), EyeMiddle = new Paint(60, 20, 36), Lid = 0.24f, LidSlope = 0.5f,
            Cloak = (distance, angle) => distance < 0.5f ? pale.Scale(1.1f)
                : deep.Mix(red, Step(0.5f, 1.2f, distance)).Mix(deep, Step(1.62f, 1.7f, distance)),
            Nail = new Paint(220, 214, 222), Slash = new Paint(255, 190, 200),
            Draw = canvas => {
                Sides(canvas, true, s => canvas.Behind(pale, White,
                    s * 0.1f, 0.75f, 0f, s * 0.9f, 0.4f, 0f, s * 1.08f, 1.0f, 0f, s * 1.0f, 1.6f, 0f, s * 0.72f, 2.2f, 20f, s * 0.62f, 1.6f, 0f, s * 0.5f, 1.15f, 0f));
                Sides(canvas, false, s => {
                    canvas.Detail(red, s * 0.5f, 1.3f, 20.05f, s * 1.1f, 1.18f, 20.05f, s * 1.08f, 1.36f, 20.05f, s * 0.56f, 1.48f, 20.05f);
                    canvas.Face(red, s * 0.58f, -0.1f, 20.8f, s * 0.95f, 0.12f, 20.3f, s * 0.95f, -0.04f, 20.3f);
                });
                canvas.Face(red, 0f, 0.8f, 20.75f, 0.1f, 0.5f, 20.9f, 0f, 0.28f, 20.95f, -0.1f, 0.5f, 20.9f);
            }
        };
    }

    private static SkinDesign GetThornrose() {
        Paint rose = new(226, 60, 110), petal = new(255, 150, 186), leaf = new(64, 124, 66), vine = new(44, 84, 50);
        return new SkinDesign {
            Dash = ThornroseDash.Get(),
            HeadTop = new Paint(255, 222, 232), HeadBottom = White,
            EyeEdge = new Paint(96, 16, 50), EyeMiddle = new Paint(240, 90, 140), Lid = 0.12f, LidSlope = 0.1f,
            Cloak = (distance, angle) => {
                var row = distance * 2.6f;
                var curve = row + 0.45f * System.Math.Abs(Sin(angle * 4 + System.Math.Floor(distance * 2.6) * 1.2));
                var part = curve - (float) System.Math.Floor(curve);
                return distance < 0.45f ? leaf.Scale(1.2f) : rose.Mix(petal, Step(0.2f, 0.9f, part)).Mix(rose.Scale(0.6f), Step(0.12f, 0f, part));
            },
            Nail = new Paint(120, 160, 110), Slash = new Paint(255, 180, 210),
            Draw = canvas => {
                Sides(canvas, true, s => {
                    canvas.Behind(vine, leaf, s * 0.5f, 0.6f, 0f, s * 0.85f, 0.45f, 0f, s * 1.4f, 1.0f, 0f, s * 1.1f, 1.6f, 0f, s * 1.3f, 2.1f, 20f, s * 0.88f, 1.6f, 0f, s * 1.1f, 1.05f, 0f);
                    canvas.Behind(vine, leaf, s * 1.15f, 0.85f, 20f, s * 1.6f, 0.75f, 20f, s * 1.3f, 1.1f, 20f);
                });
                void Rose(float x, float y, float z, float size) {
                    var points = new float[24];
                    for (var i = 0; i < 8; i++) {
                        var r = size * (i % 2 == 0 ? 1f : 0.82f);
                        points[i * 3] = x + r * Sin(i * 0.7854);
                        points[i * 3 + 1] = y + r * Sin(i * 0.7854 + 1.5708);
                        points[i * 3 + 2] = z;
                    }

                    canvas.Front(petal, rose, points);
                    canvas.Detail(rose.Scale(0.75f), x - 0.6f * size, y, z, x, y + 0.6f * size, z, x + 0.6f * size, y, z, x, y - 0.6f * size, z);
                    canvas.Detail(petal, x - 0.35f * size, y + 0.05f, z, x, y + 0.38f * size, z, x + 0.3f * size, y, z, x, y - 0.3f * size, z);
                }

                Sides(canvas, false, s => {
                    canvas.Front(leaf, leaf.Scale(1.4f), s * 0.3f, 0.75f, 20.4f, s * 0.75f, 1.05f, 0.2f, s * 1.1f, 0.62f, 20.1f, s * 0.7f, 0.6f, 0.4f);
                    Rose(s * 0.5f, 0.9f, 0.45f, 0.25f);
                });
                Rose(0f, 1.0f, 0.6f, 0.36f);
                Sides(canvas, false, s => canvas.Face(petal, s * 0.5f, -0.52f, 0.8f, s * 0.66f, -0.44f, 0.7f, s * 0.8f, -0.52f, 0.6f, s * 0.66f, -0.62f, 0.7f));
            }
        };
    }
}
