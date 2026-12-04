using System.Collections.Generic;
using DeforestTheForest.Machines;
using DeforestTheForest.UI.Vehicle;
using DeforestTheForest.Vehicles;
using TMPro;
using UnityEngine;
using Names = DeforestTheForest.GarageSystem.GarageLayout.Names;

namespace DeforestTheForest.GarageSystem
{
    /// <summary>
    /// Drives the garage animation nodes by name (BayDoor1..BayDoor4, DoorPanel, Lamp, Sock, SiloGauge, HoseReel, HoseNozzle, Nozzle,
    /// Display, LaptopScreen). Works on the primitive fallback and on the Tripo model parts alike; any missing node is skipped.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class GarageAnimator : MonoBehaviour
    {
        private const float DoorApproachDistance = 13f;
        private const float DoorLateralHalfWidth = 3.6f;
        private const float DoorHoldDistance = 5f;
        private const float DoorOpenSeconds = 1.6f;

        [SerializeField] private float beaconBlinkSpeed = 3.2f;
        [SerializeField] private float hoseMaxReach = 6f;
        [SerializeField] private Vector3 reelAxis = Vector3.right;
        [SerializeField] private bool drawProceduralHose = true;

        private PlaceableGarage _garage;
        private readonly List<Door> _doors = new List<Door>();
        private readonly List<Glow> _beacons = new List<Glow>();
        private readonly List<Glow> _canopyLights = new List<Glow>();
        private readonly List<PumpRig> _pumps = new List<PumpRig>();
        private Glow _laptopGlow;
        private Glow _consoleGlow;
        private Transform _sock;
        private Transform _gaugeFill;
        private Glow _gaugeGlow;
        private float _gaugeShown;
        private Transform _player;
        private Light _sun;
        private float _sunSearchTimer;
        private bool _built;

        private sealed class Door
        {
            public Transform Panel;
            public Vector3 ClosedLocalPos;
            public float Travel;
            public Vector3 OpenOffset;
            public float Open01;
            public float Velocity;
        }

        private sealed class Glow
        {
            public Renderer[] Renderers;
            public Color BaseColor = Color.white;
            public Color Emission = Color.white;
            public bool HasEmission;
            public bool HasBaseColor;
            public MaterialPropertyBlock Block;

            public static Glow Create(Transform node, Color fallbackEmission)
            {
                if (node == null)
                {
                    return null;
                }

                Renderer[] renderers = node.GetComponentsInChildren<Renderer>(true);
                if (renderers.Length == 0)
                {
                    return null;
                }

                Glow glow = new Glow { Renderers = renderers, Block = new MaterialPropertyBlock(), Emission = fallbackEmission };
                Material material = renderers[0].sharedMaterial;
                if (material != null)
                {
                    glow.HasBaseColor = material.HasProperty("_BaseColor");
                    if (glow.HasBaseColor)
                    {
                        glow.BaseColor = material.GetColor("_BaseColor");
                    }

                    if (material.HasProperty("_EmissionColor"))
                    {
                        Color existing = material.GetColor("_EmissionColor");
                        if (existing.maxColorComponent > 0.05f)
                        {
                            glow.Emission = existing;
                            glow.HasEmission = true;
                        }
                    }
                }

                return glow;
            }

            public void Apply(float intensity, Color? tint = null)
            {
                Color emission = (tint ?? Emission) * intensity;
                for (int i = 0; i < Renderers.Length; i++)
                {
                    Renderer r = Renderers[i];
                    if (r == null)
                    {
                        continue;
                    }

                    r.GetPropertyBlock(Block);
                    Block.SetColor("_EmissionColor", emission);
                    if (HasBaseColor && !HasEmission && !tint.HasValue)
                    {
                        Block.SetColor("_BaseColor", BaseColor * Mathf.Lerp(0.55f, 1.15f, Mathf.Clamp01(intensity)));
                    }
                    else if (tint.HasValue)
                    {
                        Block.SetColor("_BaseColor", tint.Value * 0.55f);
                    }

                    r.SetPropertyBlock(Block);
                }
            }
        }

        private sealed class PumpRig
        {
            public GaragePumpPoint Point;
            public Transform Display;
            public Transform Reel;
            public Transform HoseNozzle;
            public Transform Nozzle;
            public Vector3 RestLocalPos;
            public Quaternion RestLocalRot;
            public Vector3 ReelStartLocalEuler;
            public float Extend;
            public float ReelAngle;
            public float IdleTimer;
            public float SessionLiters;
            public TextMeshPro DisplayText;
            public Glow DisplayGlow;
            public LineRenderer Hose;
            public Transform HoseAnchor;
        }

        private void Awake()
        {
            _garage = GetComponent<PlaceableGarage>();
        }

        private void Start()
        {
            Build();
        }

        public void Build()
        {
            if (_built)
            {
                return;
            }

            _built = true;
            if (_garage == null)
            {
                _garage = GetComponent<PlaceableGarage>();
            }

            Transform root = transform;
            for (int i = 0; i < GarageLayout.BayCount; i++)
            {
                Transform bay = PlaceableGarage.FindDeep(root, Names.BayDoorName(i));
                Transform panel = bay != null ? PlaceableGarage.FindDeep(bay, Names.DoorPanel) ?? bay : null;
                if (panel == null)
                {
                    Transform bayNode = PlaceableGarage.FindDeep(root, Names.BayName(i));
                    panel = bayNode != null ? PlaceableGarage.FindDeep(bayNode, Names.DoorPanel) : null;
                }

                if (panel == null)
                {
                    _doors.Add(new Door());
                    continue;
                }

                float travel = MeasureDoorTravel(panel);
                Transform parent = panel.parent != null ? panel.parent : transform;
                Door door = new Door
                {
                    Panel = panel,
                    ClosedLocalPos = panel.localPosition,
                    Travel = travel,
                    OpenOffset = parent.InverseTransformVector(transform.up * (travel * transform.lossyScale.y))
                };
                _doors.Add(door);
            }

            Transform[] all = root.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < all.Length; i++)
            {
                string n = all[i].name;
                if (n.StartsWith(Names.Lamp))
                {
                    Glow glow = Glow.Create(all[i], new Color(2.4f, 0.12f, 0.08f));
                    if (glow != null)
                    {
                        _beacons.Add(glow);
                    }
                }
                else if (n.StartsWith("CanopyLight"))
                {
                    Glow glow = Glow.Create(all[i], new Color(1.6f, 1.55f, 1.3f));
                    if (glow != null)
                    {
                        _canopyLights.Add(glow);
                    }
                }
            }

            _sock = PlaceableGarage.FindDeep(root, Names.Sock);
            _laptopGlow = Glow.Create(PlaceableGarage.FindDeep(root, Names.LaptopScreen), new Color(0.2f, 0.85f, 1.1f));
            _consoleGlow = Glow.Create(PlaceableGarage.FindDeep(root, "ConsoleScreen"), new Color(0.3f, 0.9f, 0.6f));

            Transform gauge = PlaceableGarage.FindDeep(root, Names.SiloGauge);
            if (gauge != null)
            {
                _gaugeFill = PlaceableGarage.FindDeep(gauge, "GaugeFill");
                _gaugeGlow = Glow.Create(_gaugeFill != null ? _gaugeFill : gauge, new Color(0.3f, 1.5f, 0.5f));
            }

            if (_garage != null)
            {
                IReadOnlyList<GaragePumpPoint> pumps = _garage.Pumps;
                for (int i = 0; i < pumps.Count; i++)
                {
                    PumpRig rig = BuildPumpRig(pumps[i]);
                    if (rig != null)
                    {
                        _pumps.Add(rig);
                    }
                }
            }
        }

        private PumpRig BuildPumpRig(GaragePumpPoint point)
        {
            if (point == null)
            {
                return null;
            }

            Transform pumpRoot = point.transform;
            PumpRig rig = new PumpRig
            {
                Point = point,
                Display = PlaceableGarage.FindDeep(pumpRoot, Names.Display),
                Reel = PlaceableGarage.FindDeep(pumpRoot, Names.HoseReel),
                HoseNozzle = PlaceableGarage.FindDeep(pumpRoot, Names.HoseNozzle),
                Nozzle = PlaceableGarage.FindDeep(pumpRoot, Names.Nozzle)
            };

            if (rig.HoseNozzle == null)
            {
                rig.HoseNozzle = rig.Nozzle;
            }

            if (rig.HoseNozzle != null)
            {
                rig.RestLocalPos = pumpRoot.InverseTransformPoint(rig.HoseNozzle.position);
                rig.RestLocalRot = Quaternion.Inverse(pumpRoot.rotation) * rig.HoseNozzle.rotation;
            }

            if (rig.Reel != null)
            {
                rig.ReelStartLocalEuler = rig.Reel.localEulerAngles;
            }

            if (rig.Display != null)
            {
                rig.DisplayGlow = Glow.Create(rig.Display, new Color(0.1f, 1.1f, 0.3f));
                rig.DisplayText = CreateDisplayText(pumpRoot, rig.Display);
            }

            if (drawProceduralHose && rig.HoseNozzle != null && PlaceableGarage.FindDeep(pumpRoot, "Hose") == null)
            {
                rig.HoseAnchor = rig.Reel != null ? rig.Reel : pumpRoot;
                GameObject hoseObject = new GameObject("HoseLine");
                hoseObject.transform.SetParent(pumpRoot, false);
                rig.Hose = hoseObject.AddComponent<LineRenderer>();
                rig.Hose.useWorldSpace = true;
                rig.Hose.positionCount = 10;
                rig.Hose.startWidth = 0.045f;
                rig.Hose.endWidth = 0.045f;
                rig.Hose.numCornerVertices = 2;
                rig.Hose.numCapVertices = 2;
                rig.Hose.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                rig.Hose.sharedMaterial = GarageMaterials.GetUnlit("HoseBlack", new Color(0.06f, 0.06f, 0.07f));
            }

            return rig;
        }

        private static TextMeshPro CreateDisplayText(Transform pumpRoot, Transform display)
        {
            Renderer renderer = display.GetComponentInChildren<Renderer>();
            Bounds bounds = renderer != null ? renderer.bounds : new Bounds(display.position, new Vector3(0.4f, 0.25f, 0.05f));
            Vector3 forward = pumpRoot.forward;
            float depth = Mathf.Abs(Vector3.Dot(bounds.extents, new Vector3(Mathf.Abs(forward.x), Mathf.Abs(forward.y), Mathf.Abs(forward.z))));
            float width = Mathf.Max(0.2f, Mathf.Abs(Vector3.Dot(bounds.size, new Vector3(Mathf.Abs(pumpRoot.right.x), Mathf.Abs(pumpRoot.right.y), Mathf.Abs(pumpRoot.right.z)))));
            float height = Mathf.Max(0.12f, bounds.size.y);

            GameObject go = new GameObject("DisplayText");
            go.transform.SetParent(pumpRoot, true);
            go.transform.position = bounds.center + forward * (depth + 0.008f);
            go.transform.rotation = Quaternion.LookRotation(-forward, Vector3.up);
            TextMeshPro text = go.AddComponent<TextMeshPro>();
            text.rectTransform.sizeDelta = new Vector2(width * 0.92f, height * 0.85f);
            text.alignment = TextAlignmentOptions.Center;
            text.enableAutoSizing = true;
            text.fontSizeMin = 0.2f;
            text.fontSizeMax = 2.2f;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.fontStyle = FontStyles.Bold;
            text.color = new Color(0.35f, 1f, 0.5f);
            text.text = "0 L";
            return text;
        }

        private float MeasureDoorTravel(Transform panel)
        {
            Renderer[] renderers = panel.GetComponentsInChildren<Renderer>();
            if (renderers.Length == 0)
            {
                return GarageLayout.DoorHeight * 0.95f;
            }

            Bounds bounds = renderers[0].bounds;
            for (int i = 1; i < renderers.Length; i++)
            {
                bounds.Encapsulate(renderers[i].bounds);
            }

            float worldHeight = bounds.size.y;
            float scale = Mathf.Max(0.0001f, transform.lossyScale.y);
            return Mathf.Clamp(worldHeight / scale * 0.95f, 0.5f, 8f);
        }

        private void Update()
        {
            if (!_built)
            {
                Build();
            }

            float t = Time.time;
            UpdateDoors();
            UpdateBeacons(t);
            UpdateWindsock(t);
            UpdateGauge();
            UpdateScreens(t);
            UpdateNightLights();
            for (int i = 0; i < _pumps.Count; i++)
            {
                UpdatePump(_pumps[i], Time.deltaTime, t);
            }
        }

        // ------------------------------------------------------------------ doors

        private void UpdateDoors()
        {
            if (_doors.Count == 0 || _garage == null)
            {
                return;
            }

            bool[] wanted = new bool[_doors.Count];
            VehicleAgent driven = VehicleAgent.ActiveDriver;
            if (driven != null)
            {
                MarkApproach(driven.transform.position, wanted, DoorApproachDistance, true);
            }

            VehicleFleetManager fleet = VehicleFleetManager.Instance;
            if (fleet != null)
            {
                IReadOnlyList<FleetVehicle> vehicles = fleet.Vehicles;
                for (int i = 0; i < vehicles.Count; i++)
                {
                    if (vehicles[i] != null && vehicles[i].IsAlive)
                    {
                        MarkApproach(vehicles[i].Position, wanted, DoorHoldDistance, false);
                    }
                }
            }

            if (_garage.PanelOpen)
            {
                FleetVehicle selected = _garage.SelectedVehicle;
                int bay = selected != null && selected.IsAlive && _garage.ContainsXZ(selected.Position, 25f)
                    ? _garage.GetNearestBayIndex(selected.Position)
                    : 0;
                if (bay >= 0 && bay < wanted.Length)
                {
                    wanted[bay] = true;
                }
            }

            for (int i = 0; i < _doors.Count; i++)
            {
                Door door = _doors[i];
                if (door.Panel == null)
                {
                    continue;
                }

                door.Open01 = Mathf.SmoothDamp(door.Open01, wanted[i] ? 1f : 0f, ref door.Velocity, DoorOpenSeconds * 0.35f, 10f);
                door.Panel.localPosition = door.ClosedLocalPos + door.OpenOffset * Mathf.Clamp01(door.Open01);
            }
        }

        private void MarkApproach(Vector3 world, bool[] wanted, float distance, bool requireLateral)
        {
            Vector3 local = transform.InverseTransformPoint(world);
            if (local.z < -GarageLayout.WorkshopDepth || local.z > 4.5f + distance)
            {
                return;
            }

            for (int i = 0; i < wanted.Length && i < GarageLayout.BayCount; i++)
            {
                float lateral = Mathf.Abs(local.x - GarageLayout.BayCenterX(i));
                if (lateral > DoorLateralHalfWidth)
                {
                    continue;
                }

                if (requireLateral || local.z <= 4.5f + DoorHoldDistance)
                {
                    wanted[i] = true;
                }
            }
        }

        public float GetDoorOpen01(int bayIndex)
        {
            return bayIndex >= 0 && bayIndex < _doors.Count ? _doors[bayIndex].Open01 : 0f;
        }

        // ------------------------------------------------------------------ beacons, sock, gauge, screens

        private void UpdateBeacons(float t)
        {
            for (int i = 0; i < _beacons.Count; i++)
            {
                float phase = Mathf.Sin(t * beaconBlinkSpeed + i * 0.9f) * 0.5f + 0.5f;
                _beacons[i].Apply(0.12f + 0.88f * phase * phase);
            }
        }

        private void UpdateWindsock(float t)
        {
            if (_sock == null)
            {
                return;
            }

            float seed = _garage != null ? _garage.Number * 17.3f : 0f;
            float windYaw = Mathf.PerlinNoise(seed, t * 0.04f) * 360f;
            float strength = Mathf.Clamp01(0.25f + Mathf.PerlinNoise(seed + 5f, t * 0.25f) * 0.9f);
            float droop = Mathf.Lerp(72f, 4f, strength);
            float flutter = Mathf.Sin(t * 5f + seed) * 4f * strength;
            Quaternion target = Quaternion.Euler(droop, windYaw, flutter);
            _sock.localRotation = Quaternion.Slerp(_sock.localRotation, target, 1f - Mathf.Exp(-2.5f * Time.deltaTime));
        }

        private void UpdateGauge()
        {
            if (_garage == null || _garage.GroundSilo == null || (_gaugeFill == null && _gaugeGlow == null))
            {
                return;
            }

            float fill = _garage.GroundSilo.Fill01;
            _gaugeShown = Mathf.MoveTowards(_gaugeShown, fill, Time.deltaTime * 0.6f);
            if (_gaugeFill != null)
            {
                Vector3 scale = _gaugeFill.localScale;
                scale.y = Mathf.Max(0.001f, _gaugeShown);
                _gaugeFill.localScale = scale;
            }

            if (_gaugeGlow != null)
            {
                Color tint = _gaugeShown > 0.5f ? new Color(0.3f, 1.3f, 0.5f) : _gaugeShown > 0.2f ? new Color(1.4f, 1.0f, 0.2f) : new Color(1.6f, 0.2f, 0.12f);
                _gaugeGlow.Apply(1f, tint);
            }
        }

        private void UpdateScreens(float t)
        {
            if (_laptopGlow == null && _consoleGlow == null)
            {
                return;
            }

            if (_player == null)
            {
                Camera cam = Camera.main;
                _player = cam != null ? cam.transform : null;
            }

            bool near = false;
            if (_player != null && _garage != null)
            {
                Transform laptop = _garage.Laptop != null ? _garage.Laptop : transform;
                near = (laptop.position - _player.position).sqrMagnitude < 36f;
            }

            bool uiOpen = GarageModalShell.AnyOpen;
            float flicker = 0.92f + Mathf.PerlinNoise(t * 8f, 3.3f) * 0.16f;
            float level = (near || uiOpen ? 1.25f : 0.55f) * flicker;
            _laptopGlow?.Apply(level);
            _consoleGlow?.Apply((_garage != null && _garage.PanelOpen ? 1.2f : 0.6f) * flicker);
        }

        private void UpdateNightLights()
        {
            if (_canopyLights.Count == 0)
            {
                return;
            }

            _sunSearchTimer -= Time.deltaTime;
            if (_sun == null && _sunSearchTimer <= 0f)
            {
                _sunSearchTimer = 5f;
                _sun = RenderSettings.sun;
            }

            bool night = _sun != null && _sun.transform.forward.y > -0.05f;
            for (int i = 0; i < _canopyLights.Count; i++)
            {
                _canopyLights[i].Apply(night ? 1f : 0.05f);
            }
        }

        // ------------------------------------------------------------------ pumps

        private void UpdatePump(PumpRig rig, float dt, float t)
        {
            if (rig.Point == null || rig.Point.Pad == null)
            {
                return;
            }

            FuelStationPad pad = rig.Point.Pad;
            GarageDieselSilo silo = rig.Point.Silo;
            bool flowing = pad.IsDispensing;
            IFuelConsumer consumer = pad.LastServedConsumer;
            bool vehicleReady = consumer != null && consumer.FuelCapAnchor != null && pad.ConsumersInside.Count > 0;

            if (flowing)
            {
                rig.IdleTimer = 0f;
                rig.SessionLiters += pad.FlowLitersPerSecond * dt;
            }
            else
            {
                rig.IdleTimer += dt;
                if (rig.IdleTimer > 4f)
                {
                    rig.SessionLiters = 0f;
                }
            }

            bool wantOut = vehicleReady && (flowing || rig.IdleTimer < 0.8f);
            float previous = rig.Extend;
            rig.Extend = Mathf.MoveTowards(rig.Extend, wantOut ? 1f : 0f, dt / 1.1f);
            float eased = rig.Extend * rig.Extend * (3f - 2f * rig.Extend);

            if (rig.HoseNozzle != null)
            {
                Transform pumpRoot = rig.Point.transform;
                Vector3 restWorld = pumpRoot.TransformPoint(rig.RestLocalPos);
                Quaternion restRot = pumpRoot.rotation * rig.RestLocalRot;
                Vector3 targetWorld = restWorld;
                Quaternion targetRot = restRot;
                if (vehicleReady)
                {
                    Vector3 cap = consumer.FuelCapAnchor.position;
                    Vector3 offset = Vector3.ClampMagnitude(cap - restWorld, hoseMaxReach);
                    targetWorld = restWorld + offset;
                    Vector3 toCap = cap - targetWorld;
                    Vector3 aim = toCap.sqrMagnitude > 0.0004f ? toCap : pumpRoot.forward;
                    targetRot = Quaternion.LookRotation(aim.normalized, Vector3.up);
                }

                rig.HoseNozzle.SetPositionAndRotation(
                    Vector3.Lerp(restWorld, targetWorld, eased),
                    Quaternion.Slerp(restRot, targetRot, eased));
            }

            if (rig.Reel != null)
            {
                float velocity = Mathf.Abs(rig.Extend - previous) / Mathf.Max(dt, 0.0001f);
                rig.ReelAngle += (velocity * 900f + (flowing ? 40f : 0f)) * dt;
                rig.Reel.localRotation = Quaternion.Euler(rig.ReelStartLocalEuler) * Quaternion.AngleAxis(rig.ReelAngle, reelAxis.normalized);
            }

            if (rig.Hose != null && rig.HoseNozzle != null)
            {
                DrawHose(rig, eased);
            }

            UpdateDisplay(rig, pad, silo, flowing, t);
        }

        private static void DrawHose(PumpRig rig, float extend)
        {
            Vector3 start = rig.HoseAnchor != null ? rig.HoseAnchor.position : rig.Point.transform.position;
            Vector3 end = rig.HoseNozzle.position;
            float span = Vector3.Distance(start, end);
            float sag = Mathf.Lerp(0.18f, 0.55f, extend) + span * 0.05f;
            int count = rig.Hose.positionCount;
            for (int i = 0; i < count; i++)
            {
                float k = i / (count - 1f);
                Vector3 p = Vector3.Lerp(start, end, k);
                p.y -= Mathf.Sin(k * Mathf.PI) * sag;
                rig.Hose.SetPosition(i, p);
            }
        }

        private static void UpdateDisplay(PumpRig rig, FuelStationPad pad, GarageDieselSilo silo, bool flowing, float t)
        {
            bool empty = silo == null || silo.IsEmpty;
            Color color = empty ? new Color(1f, 0.25f, 0.2f) : flowing ? new Color(1f, 0.85f, 0.25f) : new Color(0.35f, 1f, 0.5f);
            if (rig.DisplayText != null)
            {
                string text;
                if (empty)
                {
                    text = "LEER";
                }
                else if (flowing || rig.SessionLiters > 0.5f)
                {
                    text = $"+{Mathf.FloorToInt(rig.SessionLiters)} L";
                }
                else
                {
                    text = $"{Mathf.FloorToInt(silo.StockLiters)} L";
                }

                if (rig.DisplayText.text != text)
                {
                    rig.DisplayText.text = text;
                }

                rig.DisplayText.color = color;
            }

            float blink = empty ? (Mathf.Sin(t * 6f) > 0f ? 1f : 0.25f) : 1f;
            rig.DisplayGlow?.Apply(blink, color * 1.2f);
        }
    }
}
