using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using DeforestTheForest.UI;
using DeforestTheForest.Vehicles;

namespace DeforestTheForest.UI.Vehicle
{
    public enum GarageIcon
    {
        Gauge,
        Drop,
        Box,
        Tire,
        Target,
        Bolt,
        Arrow,
        Lock,
        Cross,
        Person,
        Axe,
        Saw,
        Log,
        Stone,
        Leaf,
        Flame,
        Board
    }

    public readonly struct GarageExtraAction
    {
        public readonly string Label;
        public readonly bool Interactable;
        public readonly bool Destructive;
        public readonly Action OnClick;

        public GarageExtraAction(string label, bool interactable, Action onClick, bool destructive = false)
        {
            Label = label;
            Interactable = interactable;
            OnClick = onClick;
            Destructive = destructive;
        }
    }

    public readonly struct GarageDetailRow
    {
        public readonly string Label;
        public readonly string Value;
        public readonly Color ValueColor;

        public GarageDetailRow(string label, string value)
        {
            Label = label;
            Value = value;
            ValueColor = GarageUiKit.TextPrimary;
        }

        public GarageDetailRow(string label, string value, Color valueColor)
        {
            Label = label;
            Value = value;
            ValueColor = valueColor;
        }
    }

    /// <summary>
    /// Shared visual kit for the Garage UI: forest-green panels with wood/amber accents (same palette family as
    /// <see cref="UiTheme"/>, GameplayHud and the camp shop), procedural 9-slice sprites, icons and small widget builders.
    /// Everything is generated at runtime so the self-building garage needs no extra serialized assets.
    /// </summary>
    public static class GarageUiKit
    {
        // ------------------------------------------------------------------ palette (canonical: UiTheme / vehicle GUI)

        public static readonly Color Backdrop = UiTheme.Backdrop;
        public static readonly Color PanelFill = UiTheme.PanelFill;
        public static readonly Color PanelRim = UiTheme.PanelRim;
        public static readonly Color WellFill = UiTheme.WellFill;
        public static readonly Color RowFill = UiTheme.RowFill;
        public static readonly Color RowHover = UiTheme.RowHover;
        public static readonly Color RowPressed = UiTheme.RowPressed;
        public static readonly Color RowSelected = UiTheme.RowSelected;
        public static readonly Color RowSelectedHover = new Color(0.180f, 0.312f, 0.222f, 1f);
        public static readonly Color RowDisabled = UiTheme.RowDisabled;

        public static readonly Color Gold = UiTheme.AccentGold;
        public static readonly Color GoldHover = UiTheme.AccentGoldHover;
        public static readonly Color GoldPressed = UiTheme.AccentGoldPressed;
        public static readonly Color Wood = UiTheme.Wood;
        public static readonly Color WoodDark = UiTheme.WoodDark;
        public static readonly Color DividerGold = UiTheme.DividerGold;

        public static readonly Color ChipGreen = new Color(0.17f, 0.52f, 0.31f, 1f);
        public static readonly Color ChipGreenText = new Color(0.94f, 1f, 0.95f, 1f);
        public static readonly Color ChipDim = new Color(0.115f, 0.155f, 0.134f, 1f);
        public static readonly Color ChipDimText = new Color(0.52f, 0.60f, 0.56f, 1f);

        public static readonly Color TextPrimary = UiTheme.TextPrimary;
        public static readonly Color TextSecondary = UiTheme.TextSecondary;
        public static readonly Color TextMuted = UiTheme.TextMuted;
        public static readonly Color TextOnGold = UiTheme.TextOnAccent;
        public static readonly Color Teal = UiTheme.AccentTeal;
        public static readonly Color Danger = UiTheme.AccentDanger;
        public static readonly Color Emerald = UiTheme.AccentEmerald;
        public static readonly Color EmeraldDeep = UiTheme.AccentEmeraldDeep;
        public static readonly Color InventorySelectionRim = UiTheme.InventorySelectionRim;
        public static readonly Color InventorySelectionFill = UiTheme.InventorySelectionFill;
        public static readonly Color InventorySelectionHover = UiTheme.InventorySelectionHover;

        public static readonly Color PipOn = new Color(0.98f, 0.79f, 0.32f, 1f);
        public static readonly Color PipOff = new Color(0.20f, 0.27f, 0.23f, 1f);
        public static readonly Color LockedTint = new Color(0.30f, 0.33f, 0.32f, 1f);

        // ------------------------------------------------------------------ sprites

        private const int SpriteSize = 64;
        private const float SpriteRadius = 24f;

        private static Sprite _rounded;
        private static Sprite _border;
        private static Sprite _circle;
        private static Sprite _ring;
        private static Sprite _stripe;
        private static readonly Dictionary<GarageIcon, Sprite> IconCache = new Dictionary<GarageIcon, Sprite>();

        private delegate float Coverage(float x, float y);

        public static Sprite RoundedSprite => _rounded != null ? _rounded : (_rounded = BuildRounded(false));
        public static Sprite BorderSprite => _border != null ? _border : (_border = BuildRounded(true));
        public static Sprite CircleSprite => _circle != null ? _circle : (_circle = BuildSprite("GarageCircle", 64, (x, y) => x * x + y * y <= 1f ? 1f : 0f, Vector4.zero));
        public static Sprite RingSprite => _ring != null ? _ring : (_ring = BuildSprite("GarageRing", 64, (x, y) =>
        {
            float r = Mathf.Sqrt(x * x + y * y);
            return r <= 1f && r >= 0.82f ? 1f : 0f;
        }, Vector4.zero));

        public static Sprite StripeSprite
        {
            get
            {
                if (_stripe != null) return _stripe;
                const int size = 32;
                Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
                {
                    name = "GarageStripe",
                    wrapMode = TextureWrapMode.Repeat,
                    filterMode = FilterMode.Bilinear,
                    hideFlags = HideFlags.HideAndDontSave
                };
                Color32[] px = new Color32[size * size];
                Color32 amber = new Color32(214, 158, 60, 150);
                Color32 wood = new Color32(46, 30, 16, 235);
                for (int y = 0; y < size; y++)
                {
                    for (int x = 0; x < size; x++)
                    {
                        px[y * size + x] = ((x + y) % size) < size / 2 ? amber : wood;
                    }
                }

                tex.SetPixels32(px);
                tex.Apply(false, true);
                _stripe = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect);
                _stripe.name = "GarageStripe";
                _stripe.hideFlags = HideFlags.HideAndDontSave;
                return _stripe;
            }
        }

        public static Sprite Icon(GarageIcon kind)
        {
            if (IconCache.TryGetValue(kind, out Sprite cached) && cached != null) return cached;
            Sprite sprite = BuildSprite("GarageIcon_" + kind, 64, IconCoverage(kind), Vector4.zero);
            IconCache[kind] = sprite;
            return sprite;
        }

        public static GarageIcon IconForStat(VehicleUpgradeStat stat)
        {
            switch (stat)
            {
                case VehicleUpgradeStat.MoveSpeedMult:
                    return GarageIcon.Gauge;
                case VehicleUpgradeStat.FuelTankMult:
                case VehicleUpgradeStat.FuelConsumptionMult:
                case VehicleUpgradeStat.TankerCargoMult:
                case VehicleUpgradeStat.PumpRateMult:
                    return GarageIcon.Drop;
                case VehicleUpgradeStat.CargoCapacityAdd:
                case VehicleUpgradeStat.ExtraContainerSlot:
                case VehicleUpgradeStat.WinchPullCapacityAdd:
                    return GarageIcon.Box;
                case VehicleUpgradeStat.OffroadTractionAdd:
                case VehicleUpgradeStat.SuspensionStabilityAdd:
                    return GarageIcon.Tire;
                case VehicleUpgradeStat.WinchRangeMult:
                case VehicleUpgradeStat.CraneRangeMult:
                case VehicleUpgradeStat.HopperRadiusMult:
                case VehicleUpgradeStat.WinchPrecisionMult:
                case VehicleUpgradeStat.AutoDelimbLevel:
                    return GarageIcon.Target;
                case VehicleUpgradeStat.RotorLiftAdd:
                    return GarageIcon.Arrow;
                default:
                    return GarageIcon.Bolt;
            }
        }

        private static Sprite BuildRounded(bool ringOnly)
        {
            float radiusNorm = SpriteRadius / (SpriteSize * 0.5f);
            float thickness = 3f / (SpriteSize * 0.5f);
            Vector4 border = new Vector4(SpriteRadius, SpriteRadius, SpriteRadius, SpriteRadius);
            return BuildSprite(ringOnly ? "GarageRoundedRim" : "GarageRounded", SpriteSize, (x, y) =>
            {
                float qx = Mathf.Abs(x) - (1f - radiusNorm);
                float qy = Mathf.Abs(y) - (1f - radiusNorm);
                float ox = Mathf.Max(qx, 0f);
                float oy = Mathf.Max(qy, 0f);
                float d = Mathf.Sqrt(ox * ox + oy * oy) + Mathf.Min(Mathf.Max(qx, qy), 0f) - radiusNorm;
                if (d > 0f) return 0f;
                if (ringOnly && d < -thickness) return 0f;
                return 1f;
            }, border);
        }

        private static Sprite BuildSprite(string name, int size, Coverage coverage, Vector4 border)
        {
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = name,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave
            };

            const int ss = 3;
            Color32[] px = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float a = 0f;
                    for (int sy = 0; sy < ss; sy++)
                    {
                        for (int sx = 0; sx < ss; sx++)
                        {
                            float u = ((x + (sx + 0.5f) / ss) / size) * 2f - 1f;
                            float v = ((y + (sy + 0.5f) / ss) / size) * 2f - 1f;
                            a += coverage(u, v);
                        }
                    }

                    a /= ss * ss;
                    px[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(Mathf.Clamp01(a) * 255f));
                }
            }

            tex.SetPixels32(px);
            tex.Apply(false, true);
            Sprite sprite = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, border);
            sprite.name = name;
            sprite.hideFlags = HideFlags.HideAndDontSave;
            return sprite;
        }

        private static float SegDist(float px, float py, float ax, float ay, float bx, float by)
        {
            float abx = bx - ax;
            float aby = by - ay;
            float t = Mathf.Clamp01(((px - ax) * abx + (py - ay) * aby) / (abx * abx + aby * aby));
            float dx = px - (ax + abx * t);
            float dy = py - (ay + aby * t);
            return Mathf.Sqrt(dx * dx + dy * dy);
        }

        private static bool InPoly(float x, float y, float[] poly)
        {
            bool inside = false;
            int n = poly.Length / 2;
            for (int i = 0, j = n - 1; i < n; j = i++)
            {
                float xi = poly[i * 2], yi = poly[i * 2 + 1];
                float xj = poly[j * 2], yj = poly[j * 2 + 1];
                if (((yi > y) != (yj > y)) && (x < (xj - xi) * (y - yi) / (yj - yi) + xi))
                {
                    inside = !inside;
                }
            }

            return inside;
        }

        private static Coverage IconCoverage(GarageIcon kind)
        {
            switch (kind)
            {
                case GarageIcon.Gauge:
                    return (x, y) =>
                    {
                        float r = Mathf.Sqrt(x * x + y * y);
                        bool ring = r >= 0.66f && r <= 0.90f && !(y < -0.25f && Mathf.Abs(x) < 0.62f);
                        bool needle = SegDist(x, y, 0f, -0.05f, 0.42f, 0.42f) <= 0.075f;
                        return ring || needle || r <= 0.15f ? 1f : 0f;
                    };
                case GarageIcon.Drop:
                    return (x, y) =>
                    {
                        bool bulb = x * x + (y + 0.22f) * (y + 0.22f) <= 0.55f * 0.55f;
                        bool tip = y >= -0.22f && y <= 0.92f && Mathf.Abs(x) <= 0.55f * (0.92f - y) / 1.14f;
                        return bulb || tip ? 1f : 0f;
                    };
                case GarageIcon.Box:
                    return (x, y) =>
                    {
                        float ax = Mathf.Abs(x);
                        float ay = Mathf.Abs(y);
                        bool outer = ax <= 0.82f && ay <= 0.72f;
                        bool inner = ax <= 0.62f && ay <= 0.52f;
                        bool bar = ax <= 0.82f && ay <= 0.72f && Mathf.Abs(y - 0.12f) <= 0.09f;
                        return (outer && !inner) || bar ? 1f : 0f;
                    };
                case GarageIcon.Tire:
                    return (x, y) =>
                    {
                        float r = Mathf.Sqrt(x * x + y * y);
                        bool ring = r >= 0.62f && r <= 0.90f;
                        bool hub = r <= 0.20f;
                        bool spoke = r <= 0.66f && (SegDist(x, y, 0f, 0f, 0.55f, 0f) <= 0.07f || SegDist(x, y, 0f, 0f, -0.55f, 0f) <= 0.07f
                                                    || SegDist(x, y, 0f, 0f, 0f, 0.55f) <= 0.07f || SegDist(x, y, 0f, 0f, 0f, -0.55f) <= 0.07f);
                        return ring || hub || spoke ? 1f : 0f;
                    };
                case GarageIcon.Target:
                    return (x, y) =>
                    {
                        float r = Mathf.Sqrt(x * x + y * y);
                        float ax = Mathf.Abs(x);
                        float ay = Mathf.Abs(y);
                        bool ring = r >= 0.50f && r <= 0.68f;
                        bool dot = r <= 0.17f;
                        bool tickV = ax <= 0.06f && ay >= 0.78f && ay <= 1f;
                        bool tickH = ay <= 0.06f && ax >= 0.78f && ax <= 1f;
                        return ring || dot || tickV || tickH ? 1f : 0f;
                    };
                case GarageIcon.Bolt:
                    {
                        float[] poly = { 0.18f, 0.95f, -0.50f, -0.08f, -0.04f, -0.08f, -0.20f, -0.95f, 0.52f, 0.12f, 0.04f, 0.12f };
                        return (x, y) => InPoly(x, y, poly) ? 1f : 0f;
                    }
                case GarageIcon.Arrow:
                    {
                        float[] tri = { 0f, 0.92f, -0.62f, 0.05f, 0.62f, 0.05f };
                        return (x, y) => InPoly(x, y, tri) || (Mathf.Abs(x) <= 0.20f && y >= -0.85f && y <= 0.10f) ? 1f : 0f;
                    }
                case GarageIcon.Lock:
                    return (x, y) =>
                    {
                        bool body = Mathf.Abs(x) <= 0.62f && y >= -0.85f && y <= 0.05f;
                        float sx = x;
                        float sy = y - 0.05f;
                        float sr = Mathf.Sqrt(sx * sx + sy * sy);
                        bool shackle = sy >= 0f && sr >= 0.28f && sr <= 0.46f;
                        bool keyhole = (x * x + (y + 0.35f) * (y + 0.35f) <= 0.12f * 0.12f) || (Mathf.Abs(x) <= 0.05f && y >= -0.68f && y <= -0.35f);
                        return (body && !keyhole) || shackle ? 1f : 0f;
                    };
                case GarageIcon.Cross:
                    return (x, y) => SegDist(x, y, -0.6f, -0.6f, 0.6f, 0.6f) <= 0.11f || SegDist(x, y, -0.6f, 0.6f, 0.6f, -0.6f) <= 0.11f ? 1f : 0f;
                case GarageIcon.Axe:
                    return (x, y) =>
                    {
                        bool handle = SegDist(x, y, -0.55f, -0.82f, 0.28f, 0.55f) <= 0.10f;
                        bool head = Mathf.Abs(x - 0.42f) <= 0.38f && y >= 0.28f && y <= 0.82f;
                        bool bite = SegDist(x, y, 0.08f, 0.55f, 0.78f, 0.72f) <= 0.12f;
                        return handle || head || bite ? 1f : 0f;
                    };
                case GarageIcon.Saw:
                    return (x, y) =>
                    {
                        bool bar = Mathf.Abs(y) <= 0.16f && Mathf.Abs(x) <= 0.82f;
                        bool teeth = false;
                        for (int i = 0; i < 7; i++)
                        {
                            float tx = -0.70f + i * 0.22f;
                            teeth |= SegDist(x, y, tx, -0.16f, tx + 0.10f, -0.42f) <= 0.07f;
                        }

                        bool grip = x >= -0.90f && x <= -0.55f && y >= -0.08f && y <= 0.42f;
                        return bar || teeth || grip ? 1f : 0f;
                    };
                case GarageIcon.Log:
                    return (x, y) =>
                    {
                        float rx = x / 0.88f;
                        float ry = y / 0.48f;
                        bool body = rx * rx + ry * ry <= 1f;
                        bool ring = body && (rx * rx + ry * ry >= 0.55f);
                        bool core = x * x + y * y <= 0.08f;
                        bool bark = Mathf.Abs(x) >= 0.72f && Mathf.Abs(y) <= 0.42f;
                        return ring || core || bark ? 1f : 0f;
                    };
                case GarageIcon.Stone:
                    {
                        float[] poly = { -0.72f, 0.18f, -0.28f, 0.78f, 0.55f, 0.62f, 0.82f, -0.18f, 0.22f, -0.78f, -0.62f, -0.55f };
                        return (x, y) => InPoly(x, y, poly) ? 1f : 0f;
                    }
                case GarageIcon.Leaf:
                    return (x, y) =>
                    {
                        float tip = y - 0.15f;
                        bool blade = tip >= -0.85f && tip <= 0.70f && Mathf.Abs(x) <= 0.55f * (0.78f - Mathf.Abs(tip)) / 0.90f;
                        bool vein = SegDist(x, y, 0f, -0.72f, 0f, 0.62f) <= 0.06f;
                        return blade || vein ? 1f : 0f;
                    };
                case GarageIcon.Flame:
                    return (x, y) =>
                    {
                        bool outer = x * x + (y + 0.10f) * (y + 0.10f) <= 0.55f * 0.55f && y >= -0.72f;
                        bool tip = y >= 0.05f && y <= 0.92f && Mathf.Abs(x) <= 0.42f * (0.92f - y) / 0.87f;
                        bool hollow = x * x + (y + 0.28f) * (y + 0.28f) <= 0.22f * 0.22f;
                        return (outer || tip) && !hollow ? 1f : 0f;
                    };
                case GarageIcon.Board:
                    return (x, y) =>
                    {
                        bool plank = Mathf.Abs(x) <= 0.82f && Mathf.Abs(y) <= 0.42f;
                        bool groove = plank && Mathf.Abs(y) <= 0.08f;
                        bool end = Mathf.Abs(x) >= 0.68f && Mathf.Abs(y) <= 0.42f;
                        return (plank && !groove) || end ? 1f : 0f;
                    };
                case GarageIcon.Person:
                default:
                    return (x, y) =>
                    {
                        bool head = x * x + (y - 0.42f) * (y - 0.42f) <= 0.28f * 0.28f;
                        float ex = x / 0.68f;
                        float ey = (y + 0.55f) / 0.62f;
                        bool shoulders = ex * ex + ey * ey <= 1f;
                        return head || shoulders ? 1f : 0f;
                    };
            }
        }

        // ------------------------------------------------------------------ layout helpers

        public static RectTransform NewRect(string name, Transform parent)
        {
            GameObject go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return (RectTransform)go.transform;
        }

        public static void Stretch(RectTransform rt, float left = 0f, float right = 0f, float top = 0f, float bottom = 0f)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(left, bottom);
            rt.offsetMax = new Vector2(-right, -top);
        }

        public static LayoutElement SetLayout(GameObject go, float minW = -1f, float prefW = -1f, float minH = -1f, float prefH = -1f, float flexW = -1f, float flexH = -1f)
        {
            LayoutElement le = go.GetComponent<LayoutElement>() ?? go.AddComponent<LayoutElement>();
            le.minWidth = minW;
            le.preferredWidth = prefW;
            le.minHeight = minH;
            le.preferredHeight = prefH;
            le.flexibleWidth = flexW;
            le.flexibleHeight = flexH;
            return le;
        }

        public static HorizontalLayoutGroup AddHorizontal(GameObject go, float spacing, int l, int r, int t, int b, TextAnchor align, bool expandW = false, bool expandH = false)
        {
            HorizontalLayoutGroup h = go.GetComponent<HorizontalLayoutGroup>() ?? go.AddComponent<HorizontalLayoutGroup>();
            h.spacing = spacing;
            h.padding = new RectOffset(l, r, t, b);
            h.childAlignment = align;
            h.childControlWidth = true;
            h.childControlHeight = true;
            h.childForceExpandWidth = expandW;
            h.childForceExpandHeight = expandH;
            return h;
        }

        public static VerticalLayoutGroup AddVertical(GameObject go, float spacing, int l, int r, int t, int b, TextAnchor align, bool expandW = true, bool expandH = false)
        {
            VerticalLayoutGroup v = go.GetComponent<VerticalLayoutGroup>() ?? go.AddComponent<VerticalLayoutGroup>();
            v.spacing = spacing;
            v.padding = new RectOffset(l, r, t, b);
            v.childAlignment = align;
            v.childControlWidth = true;
            v.childControlHeight = true;
            v.childForceExpandWidth = expandW;
            v.childForceExpandHeight = expandH;
            return v;
        }

        // ------------------------------------------------------------------ widget builders

        public static Image NewImage(string name, Transform parent, Sprite sprite, Color color, bool raycast = false)
        {
            GameObject go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            go.transform.SetParent(parent, false);
            Image img = go.GetComponent<Image>();
            img.sprite = sprite;
            img.color = color;
            img.raycastTarget = raycast;
            img.type = sprite != null && sprite.border.sqrMagnitude > 0.01f ? Image.Type.Sliced : Image.Type.Simple;
            return img;
        }

        public static Image NewRounded(string name, Transform parent, Color color, float radius, bool raycast = false)
        {
            Image img = NewImage(name, parent, RoundedSprite, color, raycast);
            img.type = Image.Type.Sliced;
            img.pixelsPerUnitMultiplier = SpriteRadius / Mathf.Max(2f, radius);
            return img;
        }

        public static Image AddRim(Transform parent, Color color, float radius)
        {
            Image rim = NewImage("Rim", parent, BorderSprite, color, false);
            rim.type = Image.Type.Sliced;
            rim.pixelsPerUnitMultiplier = SpriteRadius / Mathf.Max(2f, radius);
            Stretch(rim.rectTransform);
            SetLayout(rim.gameObject).ignoreLayout = true;
            return rim;
        }

        public static TMP_Text NewText(Transform parent, string name, string text, float size, FontStyles style, Color color, TextAlignmentOptions align = TextAlignmentOptions.MidlineLeft)
        {
            GameObject go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            TextMeshProUGUI tmp = go.AddComponent<TextMeshProUGUI>();
            tmp.text = text;
            tmp.fontSize = size;
            tmp.fontStyle = style;
            tmp.color = color;
            tmp.alignment = align;
            tmp.raycastTarget = false;
            tmp.textWrappingMode = TextWrappingModes.NoWrap;
            tmp.overflowMode = TextOverflowModes.Ellipsis;
            return tmp;
        }

        public static void StyleButton(Button button, Color normal, Color hover, Color pressed, Color disabled)
        {
            button.transition = Selectable.Transition.ColorTint;
            ColorBlock cb = new ColorBlock
            {
                normalColor = normal,
                highlightedColor = hover,
                pressedColor = pressed,
                selectedColor = normal,
                disabledColor = disabled,
                colorMultiplier = 1f,
                fadeDuration = 0.07f
            };
            button.colors = cb;
            if (button.targetGraphic != null && button.gameObject.activeInHierarchy)
            {
                button.targetGraphic.CrossFadeColor(button.interactable ? normal : disabled, 0f, true, true);
            }

            Navigation nav = new Navigation { mode = Navigation.Mode.None };
            button.navigation = nav;
        }

        public static Button NewButton(Transform parent, string name, Image target)
        {
            Button b = target.gameObject.GetComponent<Button>() ?? target.gameObject.AddComponent<Button>();
            b.targetGraphic = target;
            target.color = Color.white;
            target.raycastTarget = true;
            return b;
        }

        public static void SetRowSelected(Button button, bool selected)
        {
            if (button == null) return;
            StyleButton(button, selected ? RowSelected : RowFill, selected ? RowSelectedHover : RowHover, RowPressed, RowDisabled);
            Transform rim = button.transform.Find("SelRim");
            if (rim != null) rim.gameObject.SetActive(selected);
        }

        /// <summary>Selectable rounded list row (horizontal layout, selection rim) used by the Upgrade/Fleet lists.</summary>
        public static Button NewRow(Transform parent, string name, float height, bool selected)
        {
            Image bg = NewRounded(name, parent, Color.white, 16f, true);
            Button btn = NewButton(parent, name, bg);
            AddHorizontal(bg.gameObject, 16f, 18, 14, 0, 0, TextAnchor.MiddleLeft);
            SetLayout(bg.gameObject, -1f, -1f, height, height, 1f);
            Image rim = AddRim(bg.transform, Gold, 16f);
            rim.name = "SelRim";
            SetRowSelected(btn, selected);
            return btn;
        }

        /// <summary>Vertical scroll list (mask + content with layout) filling the available space.</summary>
        public static ScrollRect NewVerticalList(Transform parent, string name, out RectTransform content)
        {
            RectTransform root = NewRect(name, parent);
            SetLayout(root.gameObject, -1f, -1f, 120f, -1f, 1f, 1f);

            RectTransform viewport = NewRect("Viewport", root);
            Stretch(viewport);
            viewport.gameObject.AddComponent<RectMask2D>();

            content = NewRect("Content", viewport);
            content.anchorMin = new Vector2(0f, 1f);
            content.anchorMax = new Vector2(1f, 1f);
            content.pivot = new Vector2(0.5f, 1f);
            content.offsetMin = Vector2.zero;
            content.offsetMax = Vector2.zero;
            AddVertical(content.gameObject, 10f, 2, 2, 2, 8, TextAnchor.UpperCenter, true, false);
            ContentSizeFitter fitter = content.gameObject.AddComponent<ContentSizeFitter>();
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            ScrollRect sr = root.gameObject.AddComponent<ScrollRect>();
            sr.viewport = viewport;
            sr.content = content;
            sr.horizontal = false;
            sr.vertical = true;
            sr.movementType = ScrollRect.MovementType.Clamped;
            sr.scrollSensitivity = 36f;
            return sr;
        }

        /// <summary>Scrollable grid (for inventory resource slots). Cell size is fixed; content grows vertically.</summary>
        public static ScrollRect NewGridList(Transform parent, string name, Vector2 cellSize, Vector2 spacing, int constraintCount, out RectTransform content)
        {
            RectTransform root = NewRect(name, parent);
            SetLayout(root.gameObject, -1f, -1f, 120f, -1f, 1f, 1f);

            RectTransform viewport = NewRect("Viewport", root);
            Stretch(viewport);
            viewport.gameObject.AddComponent<RectMask2D>();

            content = NewRect("Content", viewport);
            content.anchorMin = new Vector2(0f, 1f);
            content.anchorMax = new Vector2(1f, 1f);
            content.pivot = new Vector2(0.5f, 1f);
            content.offsetMin = Vector2.zero;
            content.offsetMax = Vector2.zero;

            GridLayoutGroup grid = content.gameObject.AddComponent<GridLayoutGroup>();
            grid.cellSize = cellSize;
            grid.spacing = spacing;
            grid.padding = new RectOffset(4, 4, 4, 8);
            grid.startCorner = GridLayoutGroup.Corner.UpperLeft;
            grid.startAxis = GridLayoutGroup.Axis.Horizontal;
            grid.childAlignment = TextAnchor.UpperLeft;
            grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            grid.constraintCount = Mathf.Max(1, constraintCount);

            ContentSizeFitter fitter = content.gameObject.AddComponent<ContentSizeFitter>();
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;

            ScrollRect sr = root.gameObject.AddComponent<ScrollRect>();
            sr.viewport = viewport;
            sr.content = content;
            sr.horizontal = false;
            sr.vertical = true;
            sr.movementType = ScrollRect.MovementType.Clamped;
            sr.scrollSensitivity = 36f;
            return sr;
        }

        /// <summary>Fixed-width quantity chip so amounts never clip against neighboring labels.</summary>
        public static TMP_Text NewQuantityBadge(Transform parent, string amount, float minWidth = 72f, float height = 40f)
        {
            Image chip = NewRounded("QtyBadge", parent, WellFill, 12f);
            AddRim(chip.transform, new Color(0.98f, 0.79f, 0.32f, 0.35f), 12f);
            AddHorizontal(chip.gameObject, 0f, 10, 10, 0, 0, TextAnchor.MiddleCenter);
            SetLayout(chip.gameObject, minWidth, minWidth, height, height);

            TMP_Text qty = NewText(chip.transform, "Qty", amount, 22f, FontStyles.Bold, Gold, TextAlignmentOptions.Center);
            qty.overflowMode = TextOverflowModes.Overflow;
            qty.textWrappingMode = TextWrappingModes.NoWrap;
            SetLayout(qty.gameObject, minWidth - 16f, -1f, height, height, 1f);
            return qty;
        }

        /// <summary>Hotkey / slot index pip (1–9) for inventory and hotbar rows.</summary>
        public static TMP_Text NewSlotKeyBadge(Transform parent, int slotNumber, float size = 28f)
        {
            Image chip = NewRounded("SlotKey", parent, WoodDark, 8f);
            AddRim(chip.transform, Gold, 8f);
            SetLayout(chip.gameObject, size, size, size, size);
            TMP_Text label = NewText(chip.transform, "Key", slotNumber.ToString(), 14f, FontStyles.Bold, Gold, TextAlignmentOptions.Center);
            label.overflowMode = TextOverflowModes.Overflow;
            Stretch(label.rectTransform);
            SetLayout(label.gameObject).ignoreLayout = true;
            return label;
        }

        /// <summary>Rounded progress bar: dark track with a coloured fill (0..1).</summary>
        public static RectTransform NewBar(Transform parent, string name, float fill01, Color fillColor, float height)
        {
            Image track = NewRounded(name, parent, new Color(0.10f, 0.15f, 0.125f, 1f), height * 0.5f);
            SetLayout(track.gameObject, 80f, -1f, height, height, 1f);
            fill01 = Mathf.Clamp01(fill01);
            if (fill01 > 0.001f)
            {
                Image fill = NewRounded("Fill", track.transform, fillColor, height * 0.5f);
                RectTransform frt = fill.rectTransform;
                frt.anchorMin = Vector2.zero;
                frt.anchorMax = new Vector2(Mathf.Max(0.04f, fill01), 1f);
                frt.offsetMin = Vector2.zero;
                frt.offsetMax = Vector2.zero;
                SetLayout(fill.gameObject).ignoreLayout = true;
            }

            return track.rectTransform;
        }

        /// <summary>Gold/wood divider bar under the thumbnail strip.</summary>
        public static Image NewDivider(Transform parent)
        {
            Image bar = NewRounded("Divider", parent, DividerGold, 4f);
            SetLayout(bar.gameObject, -1f, -1f, 7f, 7f, 1f);
            return bar;
        }

        /// <summary>Rounded panel with a subtle rim, optional hazard-stripe cap and corner bolts.</summary>
        public static RectTransform Panel(Transform parent, string name, Color fill, float radius, bool stripe, bool bolts)
        {
            Image img = NewRounded(name, parent, fill, radius, true);
            AddRim(img.transform, PanelRim, radius);
            if (stripe) AddStripe(img.transform, 22f, 9f, 8f);
            if (bolts) AddBolts(img.transform, 14f, 5f);
            return img.rectTransform;
        }

        public static void AddStripe(Transform panel, float inset, float top, float height)
        {
            Image stripe = NewImage("Stripe", panel, StripeSprite, Color.white, false);
            stripe.type = Image.Type.Tiled;
            RectTransform rt = stripe.rectTransform;
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.sizeDelta = new Vector2(-inset * 2f, height);
            rt.anchoredPosition = new Vector2(0f, -top);
            SetLayout(stripe.gameObject).ignoreLayout = true;
        }

        public static void AddBolts(Transform panel, float inset, float radius)
        {
            Vector2[] corners = { new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, 0f), new Vector2(1f, 0f) };
            for (int i = 0; i < corners.Length; i++)
            {
                Image bolt = NewImage("Bolt" + i, panel, CircleSprite, new Color(0.46f, 0.56f, 0.49f, 0.75f), false);
                RectTransform rt = bolt.rectTransform;
                rt.anchorMin = corners[i];
                rt.anchorMax = corners[i];
                rt.pivot = new Vector2(0.5f, 0.5f);
                rt.sizeDelta = new Vector2(radius * 2f, radius * 2f);
                float sx = corners[i].x > 0.5f ? -1f : 1f;
                float sy = corners[i].y > 0.5f ? -1f : 1f;
                rt.anchoredPosition = new Vector2(sx * inset, sy * inset);
                SetLayout(bolt.gameObject).ignoreLayout = true;

                Image dot = NewImage("Core", bolt.transform, CircleSprite, new Color(0.10f, 0.16f, 0.13f, 0.9f), false);
                RectTransform drt = dot.rectTransform;
                drt.anchorMin = new Vector2(0.5f, 0.5f);
                drt.anchorMax = new Vector2(0.5f, 0.5f);
                drt.sizeDelta = new Vector2(radius * 0.9f, radius * 0.9f);
                drt.anchoredPosition = Vector2.zero;
            }
        }

        public static Image NewIcon(Transform parent, string name, GarageIcon kind, Color color, float size)
        {
            Image img = NewImage(name, parent, Icon(kind), color, false);
            img.preserveAspect = true;
            SetLayout(img.gameObject, size, size, size, size);
            return img;
        }

        /// <summary>Green price tag chip (dimmed when the player cannot afford it).</summary>
        public static RectTransform PriceChip(Transform parent, string name, string text, bool affordable, float height = 42f, float fontSize = 22f)
        {
            Image bg = NewRounded(name, parent, affordable ? ChipGreen : ChipDim, height * 0.5f);
            GameObject go = bg.gameObject;
            AddHorizontal(go, 10f, 18, 20, 0, 0, TextAnchor.MiddleCenter);
            SetLayout(go, 112f, -1f, height, height);

            Image dot = NewImage("Dot", go.transform, CircleSprite, affordable ? new Color(0.94f, 1f, 0.95f, 1f) : new Color(0.40f, 0.48f, 0.44f, 1f), false);
            SetLayout(dot.gameObject, 12f, 12f, 12f, 12f);

            TMP_Text label = NewText(go.transform, "Price", text, fontSize, FontStyles.Bold, affordable ? ChipGreenText : ChipDimText, TextAlignmentOptions.Center);
            label.textWrappingMode = TextWrappingModes.NoWrap;
            SetLayout(label.gameObject, -1f, -1f, height, height);
            return bg.rectTransform;
        }

        public static RectTransform Pips(Transform parent, string name, int level, int max, float size = 14f)
        {
            RectTransform root = NewRect(name, parent);
            AddHorizontal(root.gameObject, 5f, 0, 0, 0, 0, TextAnchor.MiddleCenter);
            max = Mathf.Max(1, max);
            for (int i = 0; i < max; i++)
            {
                Image pip = NewRounded("Pip" + i, root, i < level ? PipOn : PipOff, 4f);
                SetLayout(pip.gameObject, size, size, size, size);
            }

            return root;
        }

        public static Image NewCoin(Transform parent, float size)
        {
            Image coin = NewImage("Coin", parent, CircleSprite, new Color(0.95f, 0.70f, 0.18f, 1f), false);
            SetLayout(coin.gameObject, size, size, size, size);
            Image ring = NewImage("CoinRing", coin.transform, RingSprite, new Color(0.64f, 0.42f, 0.08f, 1f), false);
            Stretch(ring.rectTransform, size * 0.06f, size * 0.06f, size * 0.06f, size * 0.06f);
            TMP_Text sign = NewText(coin.transform, "Sign", "$", size * 0.62f, FontStyles.Bold, new Color(0.45f, 0.28f, 0.04f, 1f), TextAlignmentOptions.Center);
            Stretch(sign.rectTransform);
            sign.overflowMode = TextOverflowModes.Overflow;
            return coin;
        }

        public static void StyleTab(Button tab, bool active)
        {
            if (tab == null) return;
            if (active)
            {
                StyleButton(tab, Gold, GoldHover, GoldPressed, Gold);
            }
            else
            {
                StyleButton(tab, new Color(0.075f, 0.118f, 0.096f, 1f), RowHover, RowPressed, RowDisabled);
            }

            TMP_Text label = tab.GetComponentInChildren<TMP_Text>(true);
            if (label != null)
            {
                label.color = active ? TextOnGold : TextSecondary;
                label.fontStyle = FontStyles.Bold | FontStyles.UpperCase;
            }
        }

        /// <summary>
        /// Inventory segment toggle (Werkzeuge / Ressourcen): neon emerald when active,
        /// gold reserved for garage purchase CTAs.
        /// </summary>
        public static void StyleInventoryTab(Button tab, bool active)
        {
            if (tab == null) return;
            if (active)
            {
                StyleButton(
                    tab,
                    EmeraldDeep,
                    new Color(0.22f, 0.58f, 0.38f, 1f),
                    new Color(0.10f, 0.34f, 0.22f, 1f),
                    RowDisabled);
            }
            else
            {
                StyleButton(tab, new Color(0.075f, 0.118f, 0.096f, 1f), RowHover, RowPressed, RowDisabled);
            }

            TMP_Text label = tab.GetComponentInChildren<TMP_Text>(true);
            if (label != null)
            {
                label.color = active ? TextPrimary : TextSecondary;
                label.fontStyle = FontStyles.Bold | FontStyles.UpperCase;
            }
        }

        public static Button NewTab(Transform parent, string name, string label)
        {
            Image bg = NewRounded(name, parent, Color.white, 14f, true);
            Button btn = NewButton(parent, name, bg);
            AddHorizontal(bg.gameObject, 0f, 28, 28, 0, 0, TextAnchor.MiddleCenter);
            SetLayout(bg.gameObject, 150f, -1f, 52f, 52f);
            TMP_Text text = NewText(bg.transform, "Label", label, 22f, FontStyles.Bold | FontStyles.UpperCase, TextSecondary, TextAlignmentOptions.Center);
            text.characterSpacing = 1.6f;
            SetLayout(text.gameObject, -1f, -1f, 52f, 52f);
            StyleTab(btn, false);
            return btn;
        }

        public static Button NewActionButton(Transform parent, string name, string label, float height, float fontSize, out TMP_Text labelOut)
        {
            Image bg = NewRounded(name, parent, Color.white, 16f, true);
            Button btn = NewButton(parent, name, bg);
            AddRim(bg.transform, new Color(1f, 0.94f, 0.72f, 0.45f), 16f);
            StyleButton(btn, Gold, GoldHover, GoldPressed, new Color(0.16f, 0.21f, 0.18f, 0.9f));
            AddHorizontal(bg.gameObject, 0f, 16, 16, 0, 0, TextAnchor.MiddleCenter);
            SetLayout(bg.gameObject, -1f, -1f, height, height);
            labelOut = NewText(bg.transform, "Label", label, fontSize, FontStyles.Bold | FontStyles.UpperCase, TextOnGold, TextAlignmentOptions.Center);
            labelOut.characterSpacing = 1.2f;
            SetLayout(labelOut.gameObject, -1f, -1f, height, height, 1f);
            return btn;
        }

        public static void SetActionLabelInteractable(Button btn, TMP_Text label, bool interactable)
        {
            btn.interactable = interactable;
            label.color = interactable ? TextOnGold : new Color(0.52f, 0.60f, 0.56f, 1f);
        }

        public static void ClearChildren(List<GameObject> items)
        {
            for (int i = 0; i < items.Count; i++)
            {
                GameObject go = items[i];
                if (go == null) continue;
                go.SetActive(false);
                go.transform.SetParent(null, false);
                UnityEngine.Object.Destroy(go);
            }

            items.Clear();
        }

        public static string VehicleName(VehicleDefinitionSO def)
        {
            return def != null ? def.GetDisplayName(german: true) : "—";
        }

        public static string TierLabel(VehicleTier tier)
        {
            switch (tier)
            {
                case VehicleTier.Tier1: return "Tier 1 · Starter & Transport";
                case VehicleTier.Tier2: return "Tier 2 · Forst & Bergung";
                case VehicleTier.Tier3: return "Tier 3 · Großmaschinen";
                default: return "Spezial · Luftfracht & Logistik";
            }
        }

        public static Sprite ThumbFor(VehicleDefinitionSO def)
        {
            if (def == null) return null;
            if (def.icon != null) return def.icon;
            return Icon(GarageIcon.Box);
        }

        public static void SetAnchoredBox(RectTransform rt, Vector2 anchorMin, Vector2 anchorMax, float left = 0f, float right = 0f, float top = 0f, float bottom = 0f)
        {
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.offsetMin = new Vector2(left, bottom);
            rt.offsetMax = new Vector2(-right, -top);
        }
    }

    /// <summary>
    /// Horizontal strip of vehicle thumbnail cards with selected/locked states and prev/next arrows.
    /// </summary>
    public sealed class GarageSelectorStrip
    {
        public struct Item
        {
            public Sprite Thumb;
            public string Label;
            public string Badge;
            public bool Locked;
        }

        private const float CardWidth = 228f;
        private const float CardHeight = 178f;

        private readonly List<GameObject> _cards = new List<GameObject>(16);
        private readonly List<Button> _buttons = new List<Button>(16);
        private readonly List<Image> _labelBgs = new List<Image>(16);
        private readonly List<TMP_Text> _labels = new List<TMP_Text>(16);
        private readonly List<Image> _thumbs = new List<Image>(16);
        private readonly List<bool> _locked = new List<bool>(16);

        private RectTransform _content;
        private ScrollRect _scroll;
        private GameObject _emptyHint;
        private TMP_Text _emptyText;
        private int _selected = -1;

        public RectTransform Root { get; private set; }
        public int Count => _cards.Count;

        public static GarageSelectorStrip Build(Transform parent, string name)
        {
            GarageSelectorStrip strip = new GarageSelectorStrip();
            RectTransform root = GarageUiKit.NewRect(name, parent);
            strip.Root = root;
            GarageUiKit.SetLayout(root.gameObject, -1f, -1f, CardHeight + 8f, CardHeight + 8f, 1f, 0f);

            RectTransform viewport = GarageUiKit.NewRect("Viewport", root);
            GarageUiKit.Stretch(viewport);
            viewport.gameObject.AddComponent<RectMask2D>();

            RectTransform content = GarageUiKit.NewRect("Content", viewport);
            content.anchorMin = new Vector2(0f, 0f);
            content.anchorMax = new Vector2(0f, 1f);
            content.pivot = new Vector2(0f, 0.5f);
            content.offsetMin = Vector2.zero;
            content.offsetMax = Vector2.zero;
            GarageUiKit.AddHorizontal(content.gameObject, 14f, 4, 4, 4, 4, TextAnchor.MiddleLeft, false, true);
            ContentSizeFitter fitter = content.gameObject.AddComponent<ContentSizeFitter>();
            fitter.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
            fitter.verticalFit = ContentSizeFitter.FitMode.Unconstrained;

            ScrollRect sr = root.gameObject.AddComponent<ScrollRect>();
            sr.viewport = viewport;
            sr.content = content;
            sr.horizontal = true;
            sr.vertical = false;
            sr.movementType = ScrollRect.MovementType.Clamped;
            sr.scrollSensitivity = 40f;
            sr.inertia = true;
            strip._scroll = sr;
            strip._content = content;

            strip._emptyText = GarageUiKit.NewText(root, "EmptyHint", string.Empty, 22f, FontStyles.Normal, GarageUiKit.TextSecondary, TextAlignmentOptions.Center);
            GarageUiKit.Stretch(strip._emptyText.rectTransform, 20f, 20f, 0f, 0f);
            strip._emptyText.textWrappingMode = TextWrappingModes.Normal;
            strip._emptyHint = strip._emptyText.gameObject;
            strip._emptyHint.SetActive(false);

            strip.BuildArrow(root, "ArrowLeft", true);
            strip.BuildArrow(root, "ArrowRight", false);
            return strip;
        }

        private void BuildArrow(Transform parent, string name, bool left)
        {
            Image bg = GarageUiKit.NewRounded(name, parent, Color.white, 20f, true);
            Button b = GarageUiKit.NewButton(parent, name, bg);
            GarageUiKit.StyleButton(b, new Color(0.03f, 0.06f, 0.05f, 0.88f), new Color(0.12f, 0.20f, 0.16f, 0.96f), GarageUiKit.RowPressed, GarageUiKit.RowDisabled);
            RectTransform rt = bg.rectTransform;
            rt.anchorMin = new Vector2(left ? 0f : 1f, 0.5f);
            rt.anchorMax = new Vector2(left ? 0f : 1f, 0.5f);
            rt.pivot = new Vector2(left ? 0f : 1f, 0.5f);
            rt.sizeDelta = new Vector2(40f, 64f);
            rt.anchoredPosition = new Vector2(left ? 4f : -4f, 0f);
            GarageUiKit.SetLayout(bg.gameObject).ignoreLayout = true;
            Image arrow = GarageUiKit.NewIcon(bg.transform, "Glyph", GarageIcon.Arrow, GarageUiKit.Gold, 26f);
            GarageUiKit.SetLayout(arrow.gameObject).ignoreLayout = true;
            RectTransform art = arrow.rectTransform;
            art.anchorMin = new Vector2(0.5f, 0.5f);
            art.anchorMax = new Vector2(0.5f, 0.5f);
            art.sizeDelta = new Vector2(26f, 26f);
            art.anchoredPosition = Vector2.zero;
            art.localRotation = Quaternion.Euler(0f, 0f, left ? 90f : -90f);
            float dir = left ? -1f : 1f;
            b.onClick.AddListener(() =>
            {
                if (_scroll == null) return;
                float viewW = ((RectTransform)_scroll.viewport).rect.width;
                float contentW = _content.rect.width;
                if (contentW <= viewW + 1f) return;
                float step = (CardWidth + 14f) * 2f / (contentW - viewW);
                _scroll.horizontalNormalizedPosition = Mathf.Clamp01(_scroll.horizontalNormalizedPosition + dir * step);
            });
        }

        public void SetEmptyHint(string text)
        {
            if (_emptyText != null) _emptyText.text = text ?? string.Empty;
        }

        public void Rebuild(IList<Item> items, int selected, Action<int> onSelect)
        {
            float keepScroll = _scroll != null ? _scroll.horizontalNormalizedPosition : 0f;
            GarageUiKit.ClearChildren(_cards);
            _buttons.Clear();
            _labelBgs.Clear();
            _labels.Clear();
            _thumbs.Clear();
            _locked.Clear();
            _selected = -1;

            int count = items != null ? items.Count : 0;
            if (_emptyHint != null) _emptyHint.SetActive(count == 0);

            for (int i = 0; i < count; i++)
            {
                BuildCard(items[i], i, onSelect);
            }

            SetSelected(selected);
            Canvas.ForceUpdateCanvases();
            if (_scroll != null)
            {
                _scroll.horizontalNormalizedPosition = Mathf.Clamp01(keepScroll);
            }
        }

        private void BuildCard(Item item, int index, Action<int> onSelect)
        {
            Image bg = GarageUiKit.NewRounded("Card_" + index, _content, Color.white, 18f, true);
            Button btn = GarageUiKit.NewButton(_content, bg.name, bg);
            GarageUiKit.SetLayout(bg.gameObject, CardWidth, CardWidth, CardHeight, CardHeight);
            Image selRim = GarageUiKit.AddRim(bg.transform, GarageUiKit.Gold, 18f);
            selRim.name = "SelRim";
            selRim.gameObject.SetActive(false);

            Image thumb = GarageUiKit.NewImage("Thumb", bg.transform, item.Thumb, Color.white, false);
            thumb.preserveAspect = true;
            GarageUiKit.SetAnchoredBox(thumb.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 1f), 14f, 14f, 10f, 56f);
            GarageUiKit.SetLayout(thumb.gameObject).ignoreLayout = true;

            Image labelBg = GarageUiKit.NewRounded("LabelPill", bg.transform, new Color(0.035f, 0.062f, 0.050f, 1f), 17f);
            GarageUiKit.SetAnchoredBox(labelBg.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 0f), 12f, 12f, 0f, 0f);
            labelBg.rectTransform.pivot = new Vector2(0.5f, 0f);
            labelBg.rectTransform.sizeDelta = new Vector2(-24f, 34f);
            labelBg.rectTransform.anchoredPosition = new Vector2(0f, 10f);
            GarageUiKit.SetLayout(labelBg.gameObject).ignoreLayout = true;

            TMP_Text label = GarageUiKit.NewText(labelBg.transform, "Label", item.Label ?? string.Empty, 19f, FontStyles.Bold, GarageUiKit.TextPrimary, TextAlignmentOptions.Center);
            GarageUiKit.Stretch(label.rectTransform, 8f, 8f, 0f, 0f);

            if (!string.IsNullOrEmpty(item.Badge))
            {
                Image badge = GarageUiKit.NewRounded("Badge", bg.transform, new Color(0.02f, 0.04f, 0.03f, 0.88f), 11f);
                RectTransform brt = badge.rectTransform;
                brt.anchorMin = new Vector2(0f, 1f);
                brt.anchorMax = new Vector2(0f, 1f);
                brt.pivot = new Vector2(0f, 1f);
                brt.sizeDelta = new Vector2(78f, 24f);
                brt.anchoredPosition = new Vector2(10f, -10f);
                GarageUiKit.SetLayout(badge.gameObject).ignoreLayout = true;
                TMP_Text bt = GarageUiKit.NewText(badge.transform, "Text", item.Badge, 15f, FontStyles.Bold, GarageUiKit.Gold, TextAlignmentOptions.Center);
                GarageUiKit.Stretch(bt.rectTransform);
            }

            if (item.Locked)
            {
                Image lockIcon = GarageUiKit.NewImage("Lock", bg.transform, GarageUiKit.Icon(GarageIcon.Lock), new Color(0.78f, 0.84f, 0.80f, 0.95f), false);
                RectTransform lrt = lockIcon.rectTransform;
                lrt.anchorMin = new Vector2(1f, 1f);
                lrt.anchorMax = new Vector2(1f, 1f);
                lrt.pivot = new Vector2(1f, 1f);
                lrt.sizeDelta = new Vector2(30f, 30f);
                lrt.anchoredPosition = new Vector2(-10f, -10f);
                GarageUiKit.SetLayout(lockIcon.gameObject).ignoreLayout = true;
            }

            int captured = index;
            btn.onClick.AddListener(() => onSelect?.Invoke(captured));

            _cards.Add(bg.gameObject);
            _buttons.Add(btn);
            _labelBgs.Add(labelBg);
            _labels.Add(label);
            _thumbs.Add(thumb);
            _locked.Add(item.Locked);
        }

        public void SetSelected(int selected)
        {
            _selected = selected;
            for (int i = 0; i < _buttons.Count; i++)
            {
                bool isSel = i == selected;
                bool locked = _locked[i];
                GarageUiKit.SetRowSelected(_buttons[i], isSel);
                _labelBgs[i].color = isSel ? GarageUiKit.Gold : new Color(0.035f, 0.062f, 0.050f, 1f);
                _labels[i].color = isSel ? GarageUiKit.TextOnGold : (locked ? GarageUiKit.TextMuted : GarageUiKit.TextPrimary);
                _thumbs[i].color = locked ? GarageUiKit.LockedTint : Color.white;
            }
        }

        public void ScrollToSelected()
        {
            if (_scroll == null || _selected < 0 || _selected >= _cards.Count) return;
            Canvas.ForceUpdateCanvases();
            float viewW = ((RectTransform)_scroll.viewport).rect.width;
            float contentW = _content.rect.width;
            if (contentW <= viewW + 1f) return;
            float cardCenter = 4f + _selected * (CardWidth + 14f) + CardWidth * 0.5f;
            float target = Mathf.Clamp01((cardCenter - viewW * 0.5f) / (contentW - viewW));
            _scroll.horizontalNormalizedPosition = target;
        }
    }

    /// <summary>
    /// Right-hand detail panel: category tag, name, description, four info rows, big action button and a
    /// "Danach bleiben ..." footer. Driven by whichever Garage tab is active.
    /// </summary>
    public sealed class GarageDetailView
    {
        private const int RowCount = 5;
        private const int ExtraCount = 2;

        private TMP_Text _category;
        private TMP_Text _title;
        private TMP_Text _description;
        private TMP_Text _footer;
        private TMP_Text _actionLabel;
        private TMP_Text _emptyHint;
        private Image _thumb;
        private GameObject _thumbHolder;
        private GameObject _content;
        private readonly GameObject[] _rowObjects = new GameObject[RowCount];
        private readonly TMP_Text[] _rowLabels = new TMP_Text[RowCount];
        private readonly TMP_Text[] _rowValues = new TMP_Text[RowCount];
        private Button _action;
        private Action _onAction;
        private GameObject _extraRow;
        private readonly Button[] _extraButtons = new Button[ExtraCount];
        private readonly TMP_Text[] _extraLabels = new TMP_Text[ExtraCount];
        private readonly Action[] _extraActions = new Action[ExtraCount];

        public RectTransform Root { get; private set; }

        public static GarageDetailView Build(Transform parent)
        {
            GarageDetailView view = new GarageDetailView();
            RectTransform root = GarageUiKit.Panel(parent, "DetailPanel", GarageUiKit.PanelFill, 26f, true, true);
            view.Root = root;
            GarageUiKit.SetLayout(root.gameObject, 520f, 560f, -1f, -1f, 0f, 1f);

            RectTransform content = GarageUiKit.NewRect("Content", root);
            GarageUiKit.Stretch(content, 34f, 34f, 38f, 30f);
            GarageUiKit.AddVertical(content.gameObject, 12f, 0, 0, 0, 0, TextAnchor.UpperLeft);
            view._content = content.gameObject;

            RectTransform thumbHolder = GarageUiKit.NewRect("ThumbHolder", content);
            GarageUiKit.SetLayout(thumbHolder.gameObject, -1f, -1f, 124f, 124f, 1f);
            Image thumbBg = GarageUiKit.NewRounded("ThumbBg", thumbHolder, new Color(0.024f, 0.046f, 0.037f, 0.9f), 18f);
            GarageUiKit.Stretch(thumbBg.rectTransform);
            Image thumb = GarageUiKit.NewImage("Thumb", thumbBg.transform, null, Color.white, false);
            thumb.preserveAspect = true;
            GarageUiKit.Stretch(thumb.rectTransform, 12f, 12f, 8f, 8f);
            view._thumb = thumb;
            view._thumbHolder = thumbHolder.gameObject;

            view._category = GarageUiKit.NewText(content, "Category", string.Empty, 18f, FontStyles.Bold | FontStyles.UpperCase, GarageUiKit.Teal);
            view._category.characterSpacing = 2.2f;
            GarageUiKit.SetLayout(view._category.gameObject, -1f, -1f, 26f, 26f, 1f);

            view._title = GarageUiKit.NewText(content, "Title", string.Empty, 40f, FontStyles.Bold, GarageUiKit.TextPrimary);
            view._title.textWrappingMode = TextWrappingModes.Normal;
            view._title.overflowMode = TextOverflowModes.Ellipsis;
            GarageUiKit.SetLayout(view._title.gameObject, -1f, -1f, 50f, -1f, 1f);

            view._description = GarageUiKit.NewText(content, "Description", string.Empty, 21f, FontStyles.Normal, GarageUiKit.TextSecondary, TextAlignmentOptions.TopLeft);
            view._description.textWrappingMode = TextWrappingModes.Normal;
            view._description.overflowMode = TextOverflowModes.Ellipsis;
            view._description.lineSpacing = 4f;
            GarageUiKit.SetLayout(view._description.gameObject, -1f, -1f, 80f, -1f, 1f, 1f);

            for (int i = 0; i < RowCount; i++)
            {
                Image rowBg = GarageUiKit.NewRounded("InfoRow" + i, content, new Color(0.024f, 0.046f, 0.037f, 0.96f), 12f);
                GarageUiKit.AddHorizontal(rowBg.gameObject, 8f, 18, 18, 0, 0, TextAnchor.MiddleCenter);
                GarageUiKit.SetLayout(rowBg.gameObject, -1f, -1f, 46f, 46f, 1f);
                TMP_Text label = GarageUiKit.NewText(rowBg.transform, "Label", string.Empty, 16f, FontStyles.Bold | FontStyles.UpperCase, GarageUiKit.TextMuted);
                label.characterSpacing = 1.8f;
                GarageUiKit.SetLayout(label.gameObject, 130f, 130f, 46f, 46f);
                TMP_Text value = GarageUiKit.NewText(rowBg.transform, "Value", string.Empty, 22f, FontStyles.Bold, GarageUiKit.TextPrimary, TextAlignmentOptions.MidlineRight);
                GarageUiKit.SetLayout(value.gameObject, -1f, -1f, 46f, 46f, 1f);
                view._rowObjects[i] = rowBg.gameObject;
                view._rowLabels[i] = label;
                view._rowValues[i] = value;
            }

            view._action = GarageUiKit.NewActionButton(content, "ActionButton", "Kaufen", 82f, 32f, out view._actionLabel);
            GarageUiKit.SetLayout(view._action.gameObject, -1f, -1f, 82f, 82f, 1f);
            view._action.onClick.AddListener(() => view._onAction?.Invoke());

            RectTransform extraRow = GarageUiKit.NewRect("ExtraActions", content);
            GarageUiKit.AddHorizontal(extraRow.gameObject, 12f, 0, 0, 0, 0, TextAnchor.MiddleCenter, true, true);
            GarageUiKit.SetLayout(extraRow.gameObject, -1f, -1f, 56f, 56f, 1f);
            view._extraRow = extraRow.gameObject;
            for (int i = 0; i < ExtraCount; i++)
            {
                int index = i;
                Image bg = GarageUiKit.NewRounded("Extra" + i, extraRow, Color.white, 14f, true);
                Button button = GarageUiKit.NewButton(extraRow, "Extra" + i, bg);
                GarageUiKit.AddRim(bg.transform, GarageUiKit.PanelRim, 14f);
                GarageUiKit.AddHorizontal(bg.gameObject, 0f, 12, 12, 0, 0, TextAnchor.MiddleCenter);
                GarageUiKit.SetLayout(bg.gameObject, 120f, -1f, 56f, 56f, 1f);
                TMP_Text label = GarageUiKit.NewText(bg.transform, "Label", string.Empty, 19f, FontStyles.Bold | FontStyles.UpperCase, GarageUiKit.TextPrimary, TextAlignmentOptions.Center);
                label.characterSpacing = 1f;
                GarageUiKit.SetLayout(label.gameObject, -1f, -1f, 56f, 56f, 1f);
                button.onClick.AddListener(() => view._extraActions[index]?.Invoke());
                view._extraButtons[i] = button;
                view._extraLabels[i] = label;
            }

            view._extraRow.SetActive(false);

            view._footer = GarageUiKit.NewText(content, "Footer", string.Empty, 20f, FontStyles.Bold, GarageUiKit.TextSecondary, TextAlignmentOptions.MidlineLeft);
            GarageUiKit.SetLayout(view._footer.gameObject, -1f, -1f, 28f, 28f, 1f);

            view._emptyHint = GarageUiKit.NewText(root, "EmptyHint", string.Empty, 24f, FontStyles.Normal, GarageUiKit.TextSecondary, TextAlignmentOptions.Center);
            view._emptyHint.textWrappingMode = TextWrappingModes.Normal;
            GarageUiKit.Stretch(view._emptyHint.rectTransform, 40f, 40f, 40f, 40f);
            GarageUiKit.SetLayout(view._emptyHint.gameObject).ignoreLayout = true;
            view._emptyHint.gameObject.SetActive(false);
            return view;
        }

        public void ShowEmpty(string message)
        {
            HideExtraActions();
            if (_content != null) _content.SetActive(false);
            if (_emptyHint != null)
            {
                _emptyHint.text = message;
                _emptyHint.gameObject.SetActive(true);
            }

            _onAction = null;
        }

        public void Show(string category, string title, string description, Sprite thumb, Color thumbTint)
        {
            HideExtraActions();
            if (_content != null) _content.SetActive(true);
            if (_emptyHint != null) _emptyHint.gameObject.SetActive(false);
            _category.text = category ?? string.Empty;
            _title.text = title ?? string.Empty;
            _description.text = description ?? string.Empty;
            _thumbHolder.SetActive(thumb != null);
            if (thumb != null)
            {
                _thumb.sprite = thumb;
                _thumb.color = thumbTint;
            }
        }

        public void SetRows(params GarageDetailRow[] rows)
        {
            for (int i = 0; i < RowCount; i++)
            {
                bool has = rows != null && i < rows.Length;
                _rowObjects[i].SetActive(has);
                if (!has) continue;
                _rowLabels[i].text = rows[i].Label;
                _rowValues[i].text = rows[i].Value;
                _rowValues[i].color = rows[i].ValueColor;
            }
        }

        public void SetAction(string label, bool interactable, Action onClick)
        {
            _actionLabel.text = label;
            GarageUiKit.SetActionLabelInteractable(_action, _actionLabel, interactable);
            _onAction = onClick;
        }

        /// <summary>Shows up to two small secondary buttons under the main action (repair/sell, open upgrades, ...).</summary>
        public void SetExtraActions(params GarageExtraAction[] actions)
        {
            bool any = false;
            for (int i = 0; i < ExtraCount; i++)
            {
                bool has = actions != null && i < actions.Length && !string.IsNullOrEmpty(actions[i].Label);
                _extraButtons[i].gameObject.SetActive(has);
                _extraActions[i] = has ? actions[i].OnClick : null;
                if (!has)
                {
                    continue;
                }

                any = true;
                GarageExtraAction action = actions[i];
                _extraLabels[i].text = action.Label;
                _extraButtons[i].interactable = action.Interactable;
                Color normal = action.Destructive ? new Color(0.30f, 0.13f, 0.11f, 1f) : new Color(0.080f, 0.132f, 0.106f, 1f);
                Color hover = action.Destructive ? new Color(0.46f, 0.18f, 0.15f, 1f) : GarageUiKit.RowHover;
                GarageUiKit.StyleButton(_extraButtons[i], normal, hover, GarageUiKit.RowPressed, GarageUiKit.RowDisabled);
                _extraLabels[i].color = action.Interactable ? GarageUiKit.TextPrimary : GarageUiKit.ChipDimText;
            }

            _extraRow.SetActive(any);
        }

        public void HideExtraActions()
        {
            if (_extraRow != null)
            {
                _extraRow.SetActive(false);
            }
        }

        public void SetFooter(string text, Color color)
        {
            _footer.text = text ?? string.Empty;
            _footer.color = color;
        }
    }
}
