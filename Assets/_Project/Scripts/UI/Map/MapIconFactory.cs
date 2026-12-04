using System.Collections.Generic;
using UnityEngine;

namespace DeforestTheForest.UI.Map
{
    public enum MapIconShape
    {
        PlayerArrow,
        ViewCone,
        LookoutTower,
        Cabin,
        RuinedTower,
        Kiln,
        Cairn,
        Bridge,
        Waterfall,
        Peak,
        Camp,
        Garage,
        Fuel,
        SellZone,
        Vehicle,
        WaterSpot,
        Pin,
        CompassArrow
    }

    /// <summary>
    /// Procedural crisp SDF-antialiased map sprites for landmarks, vehicles, garages, player arrow, and view cone.
    /// Zero external texture dependencies; cached for the session.
    /// </summary>
    public static class MapIconFactory
    {
        private static readonly Dictionary<MapIconShape, Sprite> Cache = new Dictionary<MapIconShape, Sprite>();

        private delegate Color32 PixelEval(float x, float y);

        public static Sprite Get(MapIconShape shape)
        {
            if (Cache.TryGetValue(shape, out Sprite cached) && cached != null)
            {
                return cached;
            }

            int size = shape == MapIconShape.ViewCone ? 128 : 64;
            Vector2 pivot = shape == MapIconShape.ViewCone ? new Vector2(0.5f, 0f) : new Vector2(0.5f, 0.5f);
            Sprite sprite = BuildSprite("MapIcon_" + shape, size, pivot, GetEvaluator(shape));
            Cache[shape] = sprite;
            return sprite;
        }

        public static MapIconShape ShapeFor(MapMarkerKind kind)
        {
            switch (kind)
            {
                case MapMarkerKind.LookoutTower: return MapIconShape.LookoutTower;
                case MapMarkerKind.HunterCabin: return MapIconShape.Cabin;
                case MapMarkerKind.RuinedWatchtower: return MapIconShape.RuinedTower;
                case MapMarkerKind.CharcoalKiln: return MapIconShape.Kiln;
                case MapMarkerKind.StoneCairn: return MapIconShape.Cairn;
                case MapMarkerKind.Footbridge:
                case MapMarkerKind.StoneBridge: return MapIconShape.Bridge;
                case MapMarkerKind.Waterfall: return MapIconShape.Waterfall;
                case MapMarkerKind.Peak: return MapIconShape.Peak;
                case MapMarkerKind.CampHub: return MapIconShape.Camp;
                case MapMarkerKind.Garage:
                case MapMarkerKind.PlacedGarage: return MapIconShape.Garage;
                case MapMarkerKind.FuelStation: return MapIconShape.Fuel;
                case MapMarkerKind.SellZone: return MapIconShape.SellZone;
                case MapMarkerKind.WaterSpot: return MapIconShape.WaterSpot;
                case MapMarkerKind.Vehicle: return MapIconShape.Vehicle;
                default: return MapIconShape.Pin;
            }
        }

        public static Color ColorFor(MapMarkerData data)
        {
            if (data == null) return Color.white;
            if (data.CustomColor.HasValue) return data.CustomColor.Value;

            switch (data.Kind)
            {
                case MapMarkerKind.LookoutTower: return new Color(0.98f, 0.82f, 0.34f, 1f);
                case MapMarkerKind.HunterCabin: return new Color(0.88f, 0.60f, 0.30f, 1f);
                case MapMarkerKind.RuinedWatchtower: return new Color(0.76f, 0.70f, 0.56f, 1f);
                case MapMarkerKind.CharcoalKiln: return new Color(0.95f, 0.48f, 0.24f, 1f);
                case MapMarkerKind.StoneCairn: return new Color(0.78f, 0.84f, 0.88f, 1f);
                case MapMarkerKind.Footbridge: return data.IsActiveOrBuilt ? new Color(0.32f, 0.92f, 0.96f, 1f) : new Color(0.95f, 0.68f, 0.24f, 1f);
                case MapMarkerKind.StoneBridge: return data.IsActiveOrBuilt ? new Color(0.32f, 0.92f, 0.96f, 1f) : new Color(0.95f, 0.68f, 0.24f, 1f);
                case MapMarkerKind.Waterfall: return new Color(0.30f, 0.88f, 1f, 1f);
                case MapMarkerKind.Peak: return new Color(0.90f, 0.95f, 1f, 1f);
                case MapMarkerKind.CampHub: return new Color(0.98f, 0.84f, 0.32f, 1f);
                case MapMarkerKind.Garage: return new Color(0.36f, 0.86f, 0.56f, 1f);
                case MapMarkerKind.PlacedGarage: return new Color(0.45f, 0.96f, 0.68f, 1f);
                case MapMarkerKind.FuelStation: return new Color(0.98f, 0.62f, 0.22f, 1f);
                case MapMarkerKind.SellZone: return new Color(0.98f, 0.80f, 0.26f, 1f);
                case MapMarkerKind.WaterSpot: return new Color(0.34f, 0.78f, 0.98f, 1f);
                case MapMarkerKind.Vehicle: return data.IsBoarded ? new Color(0.42f, 0.98f, 0.64f, 1f) : new Color(0.98f, 0.76f, 0.26f, 1f);
                default: return new Color(0.86f, 0.92f, 0.88f, 1f);
            }
        }

        private static Sprite BuildSprite(string name, int size, Vector2 pivot, PixelEval eval)
        {
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = name,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave
            };

            Color32[] px = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                float ny = ((y + 0.5f) / size) * 2f - 1f;
                for (int x = 0; x < size; x++)
                {
                    float nx = ((x + 0.5f) / size) * 2f - 1f;
                    px[y * size + x] = eval(nx, ny);
                }
            }

            tex.SetPixels32(px);
            tex.Apply(false, true);
            Sprite s = Sprite.Create(tex, new Rect(0, 0, size, size), pivot, 100f, 0, SpriteMeshType.FullRect);
            s.name = name;
            s.hideFlags = HideFlags.HideAndDontSave;
            return s;
        }

        private static PixelEval GetEvaluator(MapIconShape shape)
        {
            switch (shape)
            {
                case MapIconShape.PlayerArrow:
                    return (x, y) =>
                    {
                        float[] poly = { 0f, 0.86f, 0.62f, -0.68f, 0f, -0.34f, -0.62f, -0.68f };
                        return FillWithOutline(x, y, poly, 0.14f);
                    };

                case MapIconShape.ViewCone:
                    return (x, y) =>
                    {
                        // Pivot at bottom-center (nx=0, ny=-1); points straight up (+Y)
                        float dy = (y + 1f) * 0.5f; // 0..1 from origin to top
                        if (dy <= 0.02f || dy > 1f) return new Color32(0, 0, 0, 0);
                        float halfW = dy * 0.62f;
                        float edge = Mathf.Abs(x) - halfW;
                        if (edge > 0.04f) return new Color32(0, 0, 0, 0);
                        float edgeSoft = 1f - Mathf.Clamp01(edge / 0.04f);
                        float radial = Mathf.Pow(1f - dy, 1.35f) * Mathf.Clamp01(dy * 5f);
                        byte a = (byte)Mathf.RoundToInt(Mathf.Clamp01(edgeSoft * radial * 0.62f) * 255f);
                        return new Color32(255, 255, 255, a);
                    };

                case MapIconShape.LookoutTower:
                    return (x, y) =>
                    {
                        bool roof = InTri(x, y, 0f, 0.85f, -0.56f, 0.36f, 0.56f, 0.36f);
                        bool cab = Mathf.Abs(x) <= 0.38f && y >= 0.05f && y <= 0.38f;
                        bool legs = (SegDist(x, y, -0.26f, 0.06f, -0.44f, -0.80f) <= 0.10f)
                                    || (SegDist(x, y, 0.26f, 0.06f, 0.44f, -0.80f) <= 0.10f)
                                    || (Mathf.Abs(x) <= 0.34f && Mathf.Abs(y + 0.38f) <= 0.07f);
                        return BadgeWithShape(x, y, roof || cab || legs);
                    };

                case MapIconShape.Cabin:
                    return (x, y) =>
                    {
                        bool roof = InTri(x, y, 0f, 0.78f, -0.68f, 0.12f, 0.68f, 0.12f);
                        bool walls = Mathf.Abs(x) <= 0.48f && y >= -0.66f && y <= 0.14f;
                        bool door = Mathf.Abs(x) <= 0.14f && y >= -0.66f && y <= -0.18f;
                        return BadgeWithShape(x, y, roof || (walls && !door));
                    };

                case MapIconShape.RuinedTower:
                    return (x, y) =>
                    {
                        bool body = Mathf.Abs(x) <= 0.42f && y >= -0.72f && y <= 0.34f;
                        bool leftTooth = x >= -0.46f && x <= -0.16f && y >= 0.34f && y <= 0.66f;
                        bool rightTooth = x >= 0.12f && x <= 0.46f && y >= 0.34f && y <= 0.52f;
                        return BadgeWithShape(x, y, body || leftTooth || rightTooth);
                    };

                case MapIconShape.Kiln:
                    return (x, y) =>
                    {
                        bool dome = x * x + (y + 0.24f) * (y + 0.24f) <= 0.56f * 0.56f && y >= -0.66f;
                        bool baseBar = Mathf.Abs(x) <= 0.60f && y >= -0.68f && y <= -0.22f;
                        bool chimney = x >= 0.16f && x <= 0.40f && y >= 0.10f && y <= 0.72f;
                        bool arch = Mathf.Abs(x + 0.06f) <= 0.16f && y >= -0.68f && y <= -0.28f;
                        return BadgeWithShape(x, y, (dome || baseBar || chimney) && !arch);
                    };

                case MapIconShape.Cairn:
                    return (x, y) =>
                    {
                        bool s1 = (x / 0.56f) * (x / 0.56f) + ((y + 0.46f) / 0.24f) * ((y + 0.46f) / 0.24f) <= 1f;
                        bool s2 = (x / 0.40f) * (x / 0.40f) + ((y + 0.04f) / 0.20f) * ((y + 0.04f) / 0.20f) <= 1f;
                        bool s3 = (x / 0.24f) * (x / 0.24f) + ((y - 0.36f) / 0.18f) * ((y - 0.36f) / 0.18f) <= 1f;
                        return BadgeWithShape(x, y, s1 || s2 || s3);
                    };

                case MapIconShape.Bridge:
                    return (x, y) =>
                    {
                        bool deck = Mathf.Abs(x) <= 0.74f && y >= -0.10f && y <= 0.18f;
                        bool arch = (Mathf.Abs(x) <= 0.64f && y >= -0.52f && y <= -0.10f)
                                    && ((x / 0.42f) * (x / 0.42f) + ((y + 0.52f) / 0.34f) * ((y + 0.52f) / 0.34f) >= 1f);
                        bool rail = (SegDist(x, y, -0.66f, 0.36f, 0.66f, 0.36f) <= 0.07f)
                                    || (Mathf.Abs(x + 0.52f) <= 0.07f && y >= 0.16f && y <= 0.44f)
                                    || (Mathf.Abs(x - 0.52f) <= 0.07f && y >= 0.16f && y <= 0.44f);
                        return BadgeWithShape(x, y, deck || arch || rail);
                    };

                case MapIconShape.Waterfall:
                    return (x, y) =>
                    {
                        bool stream1 = SegDist(x, y, -0.32f, 0.70f, -0.22f, -0.28f) <= 0.11f;
                        bool stream2 = SegDist(x, y, 0.02f, 0.72f, 0.06f, -0.30f) <= 0.12f;
                        bool stream3 = SegDist(x, y, 0.34f, 0.68f, 0.28f, -0.26f) <= 0.10f;
                        bool pool = (x / 0.66f) * (x / 0.66f) + ((y + 0.52f) / 0.22f) * ((y + 0.52f) / 0.22f) <= 1f;
                        return BadgeWithShape(x, y, stream1 || stream2 || stream3 || pool);
                    };

                case MapIconShape.Peak:
                    return (x, y) =>
                    {
                        bool main = InTri(x, y, 0f, 0.78f, -0.74f, -0.62f, 0.74f, -0.62f);
                        return BadgeWithShape(x, y, main);
                    };

                case MapIconShape.Camp:
                    return (x, y) =>
                    {
                        float ax = Mathf.Abs(x);
                        float ay = Mathf.Abs(y);
                        bool star = (ax + ay <= 0.78f) && (ax <= 0.26f || ay <= 0.26f || (ax + ay <= 0.48f));
                        return BadgeWithShape(x, y, star);
                    };

                case MapIconShape.Garage:
                    return (x, y) =>
                    {
                        bool roof = InTri(x, y, 0f, 0.76f, -0.74f, 0.20f, 0.74f, 0.20f);
                        bool frame = Mathf.Abs(x) <= 0.58f && y >= -0.66f && y <= 0.22f;
                        bool bay = Mathf.Abs(x) <= 0.34f && y >= -0.66f && y <= -0.02f;
                        return BadgeWithShape(x, y, roof || (frame && !bay));
                    };

                case MapIconShape.Fuel:
                    return (x, y) =>
                    {
                        bool bulb = x * x + (y + 0.20f) * (y + 0.20f) <= 0.46f * 0.46f;
                        bool tip = y >= -0.20f && y <= 0.78f && Mathf.Abs(x) <= 0.46f * (0.78f - y) / 0.98f;
                        return BadgeWithShape(x, y, bulb || tip);
                    };

                case MapIconShape.SellZone:
                    return (x, y) =>
                    {
                        float r = Mathf.Sqrt(x * x + y * y);
                        bool outer = r <= 0.64f && r >= 0.44f;
                        bool bar = Mathf.Abs(x) <= 0.10f && Mathf.Abs(y) <= 0.50f;
                        bool cross = Mathf.Abs(y) <= 0.10f && Mathf.Abs(x) <= 0.30f;
                        return BadgeWithShape(x, y, outer || bar || cross);
                    };

                case MapIconShape.Vehicle:
                    return (x, y) =>
                    {
                        bool cab = x >= -0.68f && x <= 0.16f && y >= -0.20f && y <= 0.42f;
                        bool hood = x >= 0.14f && x <= 0.68f && y >= -0.20f && y <= 0.16f;
                        bool wheel1 = (x + 0.36f) * (x + 0.36f) + (y + 0.34f) * (y + 0.34f) <= 0.20f * 0.20f;
                        bool wheel2 = (x - 0.36f) * (x - 0.36f) + (y + 0.34f) * (y + 0.34f) <= 0.20f * 0.20f;
                        return BadgeWithShape(x, y, cab || hood || wheel1 || wheel2);
                    };

                case MapIconShape.WaterSpot:
                    return (x, y) =>
                    {
                        float r = Mathf.Sqrt(x * x + y * y);
                        bool ring = r <= 0.66f && r >= 0.36f;
                        bool core = r <= 0.22f;
                        return BadgeWithShape(x, y, ring || core);
                    };

                case MapIconShape.CompassArrow:
                    return (x, y) =>
                    {
                        float[] poly = { 0f, 0.90f, 0.54f, -0.76f, 0f, -0.44f, -0.54f, -0.76f };
                        return FillWithOutline(x, y, poly, 0.12f);
                    };

                case MapIconShape.Pin:
                default:
                    return (x, y) =>
                    {
                        float d = Mathf.Sqrt(x * x + y * y);
                        return BadgeWithShape(x, y, d <= 0.46f);
                    };
            }
        }

        private static Color32 BadgeWithShape(float x, float y, bool glyph)
        {
            float r = Mathf.Sqrt(x * x + y * y);
            if (r > 0.98f) return new Color32(0, 0, 0, 0);
            if (glyph) return new Color32(255, 255, 255, 255);
            if (r >= 0.86f)
            {
                float alpha = Mathf.Clamp01((0.98f - r) / 0.12f);
                return new Color32(14, 24, 18, (byte)Mathf.RoundToInt(alpha * 225f));
            }

            return new Color32(14, 24, 18, 215);
        }

        private static Color32 FillWithOutline(float x, float y, float[] poly, float outlineWidth)
        {
            if (InPoly(x, y, poly))
            {
                return new Color32(255, 255, 255, 255);
            }

            float minD = PolyDist(x, y, poly);
            if (minD <= outlineWidth)
            {
                float a = 1f - Mathf.Clamp01((minD - outlineWidth * 0.55f) / (outlineWidth * 0.45f));
                return new Color32(12, 20, 15, (byte)Mathf.RoundToInt(a * 240f));
            }

            return new Color32(0, 0, 0, 0);
        }

        private static bool InTri(float px, float py, float ax, float ay, float bx, float by, float cx, float cy)
        {
            float d1 = (px - bx) * (ay - by) - (ax - bx) * (py - by);
            float d2 = (px - cx) * (by - cy) - (bx - cx) * (py - cy);
            float d3 = (px - ax) * (cy - ay) - (cx - ax) * (py - ay);
            bool hasNeg = (d1 < 0) || (d2 < 0) || (d3 < 0);
            bool hasPos = (d1 > 0) || (d2 > 0) || (d3 > 0);
            return !(hasNeg && hasPos);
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

        private static float PolyDist(float x, float y, float[] poly)
        {
            float best = float.MaxValue;
            int n = poly.Length / 2;
            for (int i = 0, j = n - 1; i < n; j = i++)
            {
                float d = SegDist(x, y, poly[j * 2], poly[j * 2 + 1], poly[i * 2], poly[i * 2 + 1]);
                if (d < best) best = d;
            }

            return best;
        }

        private static float SegDist(float px, float py, float ax, float ay, float bx, float by)
        {
            float abx = bx - ax;
            float aby = by - ay;
            float len2 = abx * abx + aby * aby;
            if (len2 < 1e-6f) return Mathf.Sqrt((px - ax) * (px - ax) + (py - ay) * (py - ay));
            float t = Mathf.Clamp01(((px - ax) * abx + (py - ay) * aby) / len2);
            float dx = px - (ax + abx * t);
            float dy = py - (ay + aby * t);
            return Mathf.Sqrt(dx * dx + dy * dy);
        }
    }
}
