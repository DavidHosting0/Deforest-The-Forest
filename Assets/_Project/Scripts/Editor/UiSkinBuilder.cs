using System.IO;
using UnityEditor;
using UnityEngine;

namespace DeforestTheForest.EditorTools
{
    internal static class UiSkinBuilder
    {
        public const string ArtFolder = VerticalSliceBuilder.Root + "/Art/UI";
        public const string RoundedPath = ArtFolder + "/UiPanelRounded.png";
        public const string BorderPath = ArtFolder + "/UiPanelBorder.png";
        public const string PillPath = ArtFolder + "/UiPill.png";
        public const string ShadowPath = ArtFolder + "/UiSoftShadow.png";
        public const string GlowBarPath = ArtFolder + "/UiGlowBar.png";
        public const string ScrimPath = ArtFolder + "/UiLeftScrim.png";

        public const string IconCashPath = ArtFolder + "/Icon_Cash.png";
        public const string IconTreePath = ArtFolder + "/Icon_Tree.png";
        public const string IconLogPath = ArtFolder + "/Icon_Log.png";
        public const string IconAxePath = ArtFolder + "/Icon_Axe.png";
        public const string IconBoltPath = ArtFolder + "/Icon_Bolt.png";
        public const string IconSavePath = ArtFolder + "/Icon_Save.png";

        public static void Ensure()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Absolute(RoundedPath)) ?? Application.dataPath);

            WriteSprite(RoundedPath, RoundedPanelPng(128, 28), new Vector4(30f, 30f, 30f, 30f));
            WriteSprite(BorderPath, RoundedBorderPng(128, 28, 2.2f), new Vector4(30f, 30f, 30f, 30f));
            WriteSprite(PillPath, RoundedPanelPng(96, 44), new Vector4(44f, 44f, 44f, 44f));
            WriteSprite(ShadowPath, SoftShadowPng(128, 34), new Vector4(40f, 40f, 40f, 40f));
            WriteSprite(GlowBarPath, GlowBarPng(32, 64), Vector4.zero);
            WriteSprite(ScrimPath, ScrimPng(256, 8), Vector4.zero);

            WriteSprite(IconCashPath, IconCashPng(64), Vector4.zero);
            WriteSprite(IconTreePath, IconTreePng(64), Vector4.zero);
            WriteSprite(IconLogPath, IconLogPng(64), Vector4.zero);
            WriteSprite(IconAxePath, IconAxePng(64), Vector4.zero);
            WriteSprite(IconBoltPath, IconBoltPng(64), Vector4.zero);
            WriteSprite(IconSavePath, IconSavePng(64), Vector4.zero);
        }

        public static Sprite Rounded() => AssetDatabase.LoadAssetAtPath<Sprite>(RoundedPath);
        public static Sprite Border() => AssetDatabase.LoadAssetAtPath<Sprite>(BorderPath);
        public static Sprite Pill() => AssetDatabase.LoadAssetAtPath<Sprite>(PillPath);
        public static Sprite Shadow() => AssetDatabase.LoadAssetAtPath<Sprite>(ShadowPath);
        public static Sprite GlowBar() => AssetDatabase.LoadAssetAtPath<Sprite>(GlowBarPath);
        public static Sprite Scrim() => AssetDatabase.LoadAssetAtPath<Sprite>(ScrimPath);

        public static Sprite IconCash() => AssetDatabase.LoadAssetAtPath<Sprite>(IconCashPath);
        public static Sprite IconTree() => AssetDatabase.LoadAssetAtPath<Sprite>(IconTreePath);
        public static Sprite IconLog() => AssetDatabase.LoadAssetAtPath<Sprite>(IconLogPath);
        public static Sprite IconAxe() => AssetDatabase.LoadAssetAtPath<Sprite>(IconAxePath);
        public static Sprite IconBolt() => AssetDatabase.LoadAssetAtPath<Sprite>(IconBoltPath);
        public static Sprite IconSave() => AssetDatabase.LoadAssetAtPath<Sprite>(IconSavePath);

        private static string Absolute(string assetPath)
        {
            string projectRoot = Directory.GetParent(Application.dataPath).FullName;
            return Path.Combine(projectRoot, assetPath.Replace('/', Path.DirectorySeparatorChar));
        }

        private static void WriteSprite(string assetPath, byte[] png, Vector4 border)
        {
            File.WriteAllBytes(Absolute(assetPath), png);
            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
            TextureImporter importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
            if (importer == null) return;

            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.alphaIsTransparency = true;
            importer.mipmapEnabled = false;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.filterMode = FilterMode.Bilinear;
            importer.spriteBorder = border;
            importer.SaveAndReimport();
        }

        private static byte[] RoundedPanelPng(int size, int radius)
        {
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            float r = radius;
            for (int y = 0; y < size; y++)
            {
                float v = y / (float)(size - 1);
                // Subtle vertical sheen from slightly brighter top to deeper bottom.
                float grad = Mathf.Lerp(0.90f, 1.04f, v);
                for (int x = 0; x < size; x++)
                {
                    float dist = RoundedRectSdf(x + 0.5f, y + 0.5f, size, size, r);
                    float alpha = Mathf.Clamp01(0.5f - dist);
                    // Faint top inner highlight for modern glass depth.
                    float topRim = (v > 0.85f && dist < -0.5f && dist > -3.2f) ? 0.08f : 0f;
                    float shade = Mathf.Clamp01(grad + topRim);
                    tex.SetPixel(x, y, new Color(shade, shade, shade, alpha));
                }
            }

            return EncodeAndDestroy(tex);
        }

        private static byte[] RoundedBorderPng(int size, int radius, float thickness)
        {
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            float r = radius;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dist = RoundedRectSdf(x + 0.5f, y + 0.5f, size, size, r);
                    float outer = Mathf.Clamp01(0.5f - dist);
                    float inner = Mathf.Clamp01(0.5f - (dist + thickness));
                    float ring = Mathf.Clamp01(outer - inner);
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, ring));
                }
            }

            return EncodeAndDestroy(tex);
        }

        private static byte[] SoftShadowPng(int size, int radius)
        {
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            float inset = 18f;
            float innerSize = size - inset * 2f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dist = RoundedRectSdf(x + 0.5f - inset, y + 0.5f - inset, innerSize, innerSize, radius * 0.55f);
                    float alpha = Mathf.Clamp01(1f - Mathf.SmoothStep(-2f, inset, dist));
                    alpha = alpha * alpha * 0.65f;
                    tex.SetPixel(x, y, new Color(0f, 0f, 0f, alpha));
                }
            }

            return EncodeAndDestroy(tex);
        }

        private static byte[] GlowBarPng(int width, int height)
        {
            Texture2D tex = new Texture2D(width, height, TextureFormat.RGBA32, false);
            for (int y = 0; y < height; y++)
            {
                float v = y / (float)(height - 1);
                // Glossy top band fading into rich body tone.
                float topGlow = Mathf.SmoothStep(0.52f, 0.96f, v) * 0.22f;
                float body = Mathf.Lerp(0.84f, 1.0f, v);
                float shade = Mathf.Clamp01(body + topGlow);
                for (int x = 0; x < width; x++)
                {
                    tex.SetPixel(x, y, new Color(shade, shade, shade, 1f));
                }
            }

            return EncodeAndDestroy(tex);
        }

        private static byte[] ScrimPng(int width, int height)
        {
            Texture2D tex = new Texture2D(width, height, TextureFormat.RGBA32, false);
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    float t = x / (float)(width - 1);
                    float alpha = Mathf.Pow(1f - Mathf.SmoothStep(0f, 1f, t), 1.35f);
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, alpha));
                }
            }

            return EncodeAndDestroy(tex);
        }

        private static byte[] IconCashPng(int size)
        {
            Texture2D tex = ClearTex(size);
            float c = size * 0.5f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = (x + 0.5f - c) / (size * 0.44f);
                    float dy = (y + 0.5f - c) / (size * 0.44f);
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    float ring = Mathf.Clamp01(1f - Mathf.Abs(r - 0.86f) * 9f);
                    float inner = Mathf.Clamp01(1f - (r - 0.62f) * 14f) * 0.26f;
                    // Vertical coin stem + diamond center emblem.
                    float diamond = Mathf.Clamp01(1f - ((Mathf.Abs(dx) * 1.4f + Mathf.Abs(dy)) - 0.45f) * 12f);
                    float a = Mathf.Clamp01(Mathf.Max(ring, Mathf.Max(inner, diamond)));
                    if (a > 0.01f) tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
                }
            }

            return EncodeAndDestroy(tex);
        }

        private static byte[] IconTreePng(int size)
        {
            Texture2D tex = ClearTex(size);
            for (int y = 0; y < size; y++)
            {
                float ny = (y + 0.5f) / size;
                for (int x = 0; x < size; x++)
                {
                    float nx = Mathf.Abs(((x + 0.5f) / size) - 0.5f);
                    float trunk = (ny >= 0.08f && ny <= 0.30f && nx <= 0.085f) ? 1f : 0f;
                    float tier1 = TriangleMask(nx, ny, 0.25f, 0.60f, 0.40f);
                    float tier2 = TriangleMask(nx, ny, 0.45f, 0.78f, 0.32f);
                    float tier3 = TriangleMask(nx, ny, 0.64f, 0.94f, 0.22f);
                    float a = Mathf.Clamp01(Mathf.Max(Mathf.Max(trunk, tier1), Mathf.Max(tier2, tier3)));
                    if (a > 0.01f) tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
                }
            }

            return EncodeAndDestroy(tex);
        }

        private static byte[] IconLogPng(int size)
        {
            Texture2D tex = ClearTex(size);
            for (int y = 0; y < size; y++)
            {
                float ny = (y + 0.5f) / size;
                for (int x = 0; x < size; x++)
                {
                    float nx = (x + 0.5f) / size;
                    float body = (nx >= 0.14f && nx <= 0.74f && Mathf.Abs(ny - 0.5f) <= 0.22f) ? 1f : 0f;
                    float dx = (nx - 0.74f) / 0.14f;
                    float dy = (ny - 0.5f) / 0.22f;
                    float endDist = Mathf.Sqrt(dx * dx + dy * dy);
                    float endCap = Mathf.Clamp01((1.05f - endDist) * 8f);
                    float ringCut = Mathf.Clamp01(1f - Mathf.Abs(endDist - 0.58f) * 8f);
                    float a = Mathf.Clamp01(Mathf.Max(body, endCap));
                    float shade = (endCap > 0.5f) ? Mathf.Lerp(0.75f, 1f, 1f - ringCut * 0.55f) : 0.94f;
                    if (a > 0.01f) tex.SetPixel(x, y, new Color(shade, shade, shade, a));
                }
            }

            return EncodeAndDestroy(tex);
        }

        private static byte[] IconAxePng(int size)
        {
            Texture2D tex = ClearTex(size);
            for (int y = 0; y < size; y++)
            {
                float ny = (y + 0.5f) / size;
                for (int x = 0; x < size; x++)
                {
                    float nx = (x + 0.5f) / size;
                    // Diagonal handle from bottom-left to top-right.
                    float handleDist = DistanceToSegment(new Vector2(nx, ny), new Vector2(0.18f, 0.16f), new Vector2(0.76f, 0.74f));
                    float handle = Mathf.Clamp01((0.06f - handleDist) * 30f);
                    // Curved axe blade near top-right.
                    Vector2 headCenter = new Vector2(0.68f, 0.66f);
                    Vector2 d = new Vector2(nx, ny) - headCenter;
                    float rotX = d.x * 0.707f + d.y * 0.707f;
                    float rotY = -d.x * 0.707f + d.y * 0.707f;
                    float blade = (rotX >= -0.06f && rotX <= 0.16f && rotY >= -0.26f && rotY <= 0.08f
                        && Mathf.Sqrt(rotX * rotX * 2f + rotY * rotY) <= 0.27f) ? 1f : 0f;
                    float a = Mathf.Clamp01(Mathf.Max(handle, blade));
                    if (a > 0.01f) tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
                }
            }

            return EncodeAndDestroy(tex);
        }

        private static byte[] IconBoltPng(int size)
        {
            Texture2D tex = ClearTex(size);
            for (int y = 0; y < size; y++)
            {
                float ny = (y + 0.5f) / size;
                for (int x = 0; x < size; x++)
                {
                    float nx = (x + 0.5f) / size;
                    float upper = (ny >= 0.48f && ny <= 0.92f && nx >= Mathf.Lerp(0.28f, 0.52f, (ny - 0.48f) / 0.44f) && nx <= Mathf.Lerp(0.62f, 0.72f, (ny - 0.48f) / 0.44f)) ? 1f : 0f;
                    float lower = (ny >= 0.08f && ny <= 0.54f && nx >= Mathf.Lerp(0.28f, 0.44f, (ny - 0.08f) / 0.46f) && nx <= Mathf.Lerp(0.46f, 0.72f, (ny - 0.08f) / 0.46f)) ? 1f : 0f;
                    float a = Mathf.Max(upper, lower);
                    if (a > 0.01f) tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
                }
            }

            return EncodeAndDestroy(tex);
        }

        private static byte[] IconSavePng(int size)
        {
            Texture2D tex = ClearTex(size);
            for (int y = 0; y < size; y++)
            {
                float ny = (y + 0.5f) / size;
                for (int x = 0; x < size; x++)
                {
                    float nx = (x + 0.5f) / size;
                    bool inside = nx >= 0.16f && nx <= 0.84f && ny >= 0.16f && ny <= 0.84f && (nx + ny <= 1.54f);
                    bool topCut = nx >= 0.30f && nx <= 0.66f && ny >= 0.62f && ny <= 0.84f;
                    bool botCut = nx >= 0.28f && nx <= 0.72f && ny >= 0.22f && ny <= 0.46f;
                    if (inside && !topCut && !botCut)
                    {
                        tex.SetPixel(x, y, Color.white);
                    }
                    else if (botCut && (Mathf.Abs(ny - 0.34f) < 0.03f || Mathf.Abs(ny - 0.28f) < 0.025f))
                    {
                        tex.SetPixel(x, y, new Color(1f, 1f, 1f, 0.5f));
                    }
                }
            }

            return EncodeAndDestroy(tex);
        }

        private static float TriangleMask(float absX, float y, float yMin, float yMax, float halfBase)
        {
            if (y < yMin || y > yMax) return 0f;
            float t = (y - yMin) / Mathf.Max(0.001f, yMax - yMin);
            float allowed = halfBase * (1f - t);
            return Mathf.Clamp01((allowed - absX) * 24f);
        }

        private static float DistanceToSegment(Vector2 p, Vector2 a, Vector2 b)
        {
            Vector2 ab = b - a;
            float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(0.0001f, ab.sqrMagnitude));
            return Vector2.Distance(p, a + ab * t);
        }

        private static float RoundedRectSdf(float px, float py, float width, float height, float r)
        {
            float dx = px < r ? r - px : (px > width - r ? px - (width - r) : 0f);
            float dy = py < r ? r - py : (py > height - r ? py - (height - r) : 0f);
            return Mathf.Sqrt(dx * dx + dy * dy) - r;
        }

        private static Texture2D ClearTex(int size)
        {
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            Color[] clear = new Color[size * size];
            tex.SetPixels(clear);
            return tex;
        }

        private static byte[] EncodeAndDestroy(Texture2D tex)
        {
            tex.Apply();
            byte[] png = tex.EncodeToPNG();
            Object.DestroyImmediate(tex);
            return png;
        }
    }
}
