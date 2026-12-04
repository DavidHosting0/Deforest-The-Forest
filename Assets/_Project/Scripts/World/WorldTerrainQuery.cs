using System;
using System.Collections.Generic;
using UnityEngine;

namespace DeforestTheForest.World
{
    /// <summary>
    /// Runtime gameplay queries on top of <see cref="WorldBiomeMap"/>: surface speed, river depth, deep-water blocking,
    /// bridge decks, trail wear, swamp drag and steep hill slopes. All members are static and allocation-free per call.
    /// </summary>
    public static class WorldTerrainQuery
    {
        public const string DeepWaterWarning = "Too deep - build a bridge at the crossing!";

        private sealed class BridgeRecord
        {
            public string Id;
            public Vector3 Center;
            public Quaternion Rotation;
            public Quaternion InverseRotation;
            public float HalfWidth;
            public float HalfLength;
            public float DeckY;
        }

        private static readonly List<BridgeRecord> Bridges = new List<BridgeRecord>();
        private static Terrain _terrain;
        private static float _hintCooldownUntil;

        /// <summary>Raised (throttled) when a vehicle or player is stopped by deep water. HUD shows the text.</summary>
        public static event Action<string> DeepWaterBlocked;

        private static WorldSpeedParams Speed => WorldBiomeConfigSO.Active.speed;
        private static WorldTrailParams Trail => WorldBiomeConfigSO.Active.trail;

        // ---------------------------------------------------------------- bridges

        public static void RegisterBridge(string id, Vector3 deckCenter, float yawDegrees, float halfWidth, float halfLength, float deckY)
        {
            UnregisterBridge(id);
            Quaternion rot = Quaternion.Euler(0f, yawDegrees, 0f);
            Bridges.Add(new BridgeRecord
            {
                Id = id,
                Center = deckCenter,
                Rotation = rot,
                InverseRotation = Quaternion.Inverse(rot),
                HalfWidth = halfWidth,
                HalfLength = halfLength,
                DeckY = deckY
            });
        }

        public static void UnregisterBridge(string id)
        {
            for (int i = Bridges.Count - 1; i >= 0; i--)
            {
                if (Bridges[i].Id == id)
                {
                    Bridges.RemoveAt(i);
                }
            }
        }

        public static void ClearBridges()
        {
            Bridges.Clear();
        }

        public static bool IsBridgeBuilt(string id)
        {
            for (int i = 0; i < Bridges.Count; i++)
            {
                if (Bridges[i].Id == id)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>True when the position is on top of a built bridge deck (not swimming beneath it).</summary>
        public static bool IsOnBridge(Vector3 pos, out float deckY)
        {
            for (int i = 0; i < Bridges.Count; i++)
            {
                BridgeRecord b = Bridges[i];
                Vector3 local = b.InverseRotation * (pos - b.Center);
                if (Mathf.Abs(local.x) <= b.HalfWidth + 0.3f && Mathf.Abs(local.z) <= b.HalfLength && pos.y >= b.DeckY - 0.9f)
                {
                    deckY = b.DeckY;
                    return true;
                }
            }

            deckY = 0f;
            return false;
        }

        // ---------------------------------------------------------------- terrain and water

        public static float GetGroundHeight(float wx, float wz)
        {
            Terrain t = ActiveTerrain();
            if (t != null && t.terrainData != null)
            {
                return t.SampleHeight(new Vector3(wx, 0f, wz)) + t.transform.position.y;
            }

            return WorldBiomeMap.SampleHeightMeters(wx, wz);
        }

        public static float GetSlopeDegrees(float wx, float wz)
        {
            Terrain t = ActiveTerrain();
            if (t != null && t.terrainData != null)
            {
                Vector3 origin = t.transform.position;
                Vector3 size = t.terrainData.size;
                float u = Mathf.Clamp01((wx - origin.x) / size.x);
                float v = Mathf.Clamp01((wz - origin.z) / size.z);
                return t.terrainData.GetSteepness(u, v);
            }

            return WorldBiomeMap.SampleSlopeDegrees(wx, wz);
        }

        /// <summary>Depth of river or pool water above the ground at this position (0 on dry land or on a bridge).</summary>
        public static float GetWaterDepth(Vector3 pos)
        {
            if (IsOnBridge(pos, out _))
            {
                return 0f;
            }

            if (!WorldBiomeMap.TrySampleWaterSurface(pos.x, pos.z, out float surface))
            {
                return 0f;
            }

            float ground = GetGroundHeight(pos.x, pos.z);
            return Mathf.Max(0f, surface - ground);
        }

        public static bool IsDeepWaterBlocked(Vector3 pos)
        {
            if (IsOnBridge(pos, out _))
            {
                return false;
            }

            return GetWaterDepth(pos) >= Speed.deepWaterDepth;
        }

        /// <summary>Same as <see cref="IsDeepWaterBlocked"/> but also raises the throttled hint event.</summary>
        public static bool IsDeepWaterBlockedWithHint(Vector3 pos)
        {
            bool blocked = IsDeepWaterBlocked(pos);
            if (blocked && Time.unscaledTime >= _hintCooldownUntil)
            {
                _hintCooldownUntil = Time.unscaledTime + 2.5f;
                DeepWaterBlocked?.Invoke(DeepWaterWarning);
            }

            return blocked;
        }

        /// <summary>Horizontal unit vector pointing away from the nearest river centre (toward the dry bank).</summary>
        public static Vector3 GetBankPushDirection(Vector3 pos)
        {
            const float step = 2f;
            float dx = WorldBiomeMap.SampleRiverSignedDist(pos.x + step, pos.z) - WorldBiomeMap.SampleRiverSignedDist(pos.x - step, pos.z);
            float dz = WorldBiomeMap.SampleRiverSignedDist(pos.x, pos.z + step) - WorldBiomeMap.SampleRiverSignedDist(pos.x, pos.z - step);
            Vector3 dir = new Vector3(dx, 0f, dz);
            return dir.sqrMagnitude > 1e-6f ? dir.normalized : Vector3.zero;
        }

        // ---------------------------------------------------------------- speed

        /// <summary>
        /// Evaluation order: bridge deck, river depth, then trail bonus combined with the biome modifier
        /// (swamp drag, steep hill slope, stony ground). Foot speeds multiply the player walk speed, vehicle
        /// speeds multiply the vehicle drive speed.
        /// </summary>
        public static float GetSurfaceSpeedMultiplier(Vector3 pos, bool isVehicle)
        {
            WorldSpeedParams sp = Speed;
            if (IsOnBridge(pos, out _))
            {
                return isVehicle ? sp.bridgeVehicle : sp.bridgeFoot;
            }

            float depth = GetWaterDepth(pos);
            if (depth > 0.03f)
            {
                float ford = isVehicle ? sp.fordVehicle : sp.fordFoot;
                float deep = isVehicle ? sp.deepWaterVehicle : sp.deepWaterFoot;
                float shallowBlend = Smooth(0.03f, Mathf.Max(0.05f, sp.shallowWaterMinDepth), depth);
                float shallow = Mathf.Lerp(1f, ford, shallowBlend);
                float deepBlend = Smooth(sp.fordMaxDepth, sp.deepWaterDepth, depth);
                return Mathf.Lerp(shallow, deep, deepBlend);
            }

            float wear01 = TerrainWearSystem.TrySampleWear01(pos.x, pos.z);
            bool onTrail = wear01 * 255f >= Trail.wornTrailThreshold
                           || WorldBiomeMap.ForestRoadDistance(pos.x, pos.z) <= Trail.roadCountsAsTrailRadius;
            BiomeType biome = WorldBiomeMap.SamplePrimaryBiome(pos.x, pos.z);

            if (biome == BiomeType.SwampMoor)
            {
                float swamp = isVehicle ? sp.swampVehicle : sp.swampFoot;
                float worn = Smooth(0.25f, 0.9f, wear01);
                return Mathf.Lerp(swamp, Mathf.Max(swamp, sp.swampWornTrailMax), worn);
            }

            float multiplier = 1f;
            if (onTrail)
            {
                multiplier *= isVehicle ? sp.wornTrailVehicle : sp.wornTrailFoot;
            }

            if (biome == BiomeType.HillyHardwood && GetSlopeDegrees(pos.x, pos.z) >= sp.steepHillSlopeDegrees)
            {
                multiplier *= isVehicle ? sp.steepHillVehicle : sp.steepHillFoot;
            }
            else if (biome == BiomeType.StonyRocky)
            {
                multiplier *= isVehicle ? sp.stonyVehicle : sp.stonyFoot;
            }

            return multiplier;
        }

        private static Terrain ActiveTerrain()
        {
            if (_terrain == null)
            {
                _terrain = Terrain.activeTerrain;
            }

            return _terrain;
        }

        private static float Smooth(float e0, float e1, float x)
        {
            if (e1 <= e0)
            {
                return x >= e1 ? 1f : 0f;
            }

            float t = Mathf.Clamp01((x - e0) / (e1 - e0));
            return t * t * (3f - 2f * t);
        }
    }
}
