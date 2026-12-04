using System;
using System.Collections.Generic;
using DeforestTheForest.Vehicles;
using UnityEngine;
using Names = DeforestTheForest.GarageSystem.GarageLayout.Names;

namespace DeforestTheForest.GarageSystem
{
    /// <summary>
    /// One placed garage. Owns its own diesel silo and heli tank (per-garage stock), its order history, bay spawn points and
    /// roof helipad. The vehicle fleet (<see cref="VehicleFleetManager"/>) and the vehicle panel are shared by all garages.
    /// </summary>
    public sealed class PlaceableGarage : MonoBehaviour
    {
        private static readonly List<PlaceableGarage> Instances = new List<PlaceableGarage>();

        [SerializeField] private string garageId;
        [SerializeField] private int number = 1;
        [SerializeField] private GarageDieselSilo groundSilo;
        [SerializeField] private GarageDieselSilo heliTank;
        [SerializeField] private Transform servicePad;
        [SerializeField] private Transform heliSurface;
        [SerializeField] private Transform laptop;
        [SerializeField] private Transform workshopConsole;
        [SerializeField] private Transform[] bays = Array.Empty<Transform>();
        [SerializeField] private Transform[] spawnPoints = Array.Empty<Transform>();
        [SerializeField] private Vector2 heliHalfExtents = GarageLayout.HeliPadHalfExtents;
        [SerializeField] private List<GarageOrderRecord> orders = new List<GarageOrderRecord>();
        [SerializeField] private int nextOrderNumber = 1;

        private readonly List<FuelStationPad> _pads = new List<FuelStationPad>();
        private readonly List<GaragePumpPoint> _pumps = new List<GaragePumpPoint>();
        private bool _registered;

        public static IReadOnlyList<PlaceableGarage> All => Instances;

        public static event Action<PlaceableGarage> Registered;
        public static event Action<PlaceableGarage> Unregistered;

        public event Action<PlaceableGarage> Changed;

        public string GarageId => garageId;
        public int Number => number;
        public string DisplayName => "Garage " + number;
        public GarageDieselSilo GroundSilo => groundSilo;
        public GarageDieselSilo HeliTank => heliTank;
        public Transform ServicePad => servicePad;
        public Transform HeliSurface => heliSurface;
        public Transform Laptop => laptop;
        public Transform WorkshopConsole => workshopConsole;
        public IReadOnlyList<Transform> Bays => bays;
        public IReadOnlyList<Transform> SpawnPoints => spawnPoints;
        public IReadOnlyList<FuelStationPad> Pads => _pads;
        public IReadOnlyList<GaragePumpPoint> Pumps => _pumps;
        public IReadOnlyList<GarageOrderRecord> Orders => orders;
        public int NextOrderNumber => nextOrderNumber;

        /// <summary>True while the shared vehicle panel is open at this garage (drives the bay doors).</summary>
        public bool PanelOpen { get; private set; }

        /// <summary>Vehicle currently highlighted in the shared vehicle panel while it is open at this garage.</summary>
        public FleetVehicle SelectedVehicle { get; private set; }

        public Vector3 ServicePadPosition => servicePad != null ? servicePad.position : transform.TransformPoint(GarageLayout.ServicePadLocal);

        private void Awake()
        {
            AutoWire();
        }

        private void OnEnable()
        {
            if (!_registered)
            {
                _registered = true;
                Instances.Add(this);
                Registered?.Invoke(this);
            }
        }

        private void OnDisable()
        {
            if (_registered)
            {
                _registered = false;
                Instances.Remove(this);
                Unregistered?.Invoke(this);
            }
        }

        public void Initialize(string id, int garageNumber)
        {
            garageId = id;
            number = garageNumber;
            Notify();
        }

        /// <summary>Resolves silo, pump, bay and anchor references from node names; safe to call repeatedly.</summary>
        public void AutoWire()
        {
            Transform root = transform;
            if (groundSilo == null)
            {
                groundSilo = FindTank(root, Names.DieselSilo);
            }

            if (heliTank == null)
            {
                heliTank = FindTank(root, Names.HeliTank);
            }

            servicePad = servicePad != null ? servicePad : FindDeep(root, Names.ServicePad);
            heliSurface = heliSurface != null ? heliSurface : FindDeep(root, Names.HeliPadSurface);
            laptop = laptop != null ? laptop : FindDeep(root, Names.Laptop);
            workshopConsole = workshopConsole != null ? workshopConsole : FindDeep(root, Names.Console);

            if (bays == null || bays.Length != GarageLayout.BayCount || Array.IndexOf(bays, null) >= 0)
            {
                bays = new Transform[GarageLayout.BayCount];
                for (int i = 0; i < bays.Length; i++)
                {
                    bays[i] = FindDeep(root, Names.BayDoorName(i)) ?? FindDeep(root, Names.BayName(i));
                }
            }

            if (spawnPoints == null || spawnPoints.Length != GarageLayout.BayCount || Array.IndexOf(spawnPoints, null) >= 0)
            {
                spawnPoints = new Transform[GarageLayout.BayCount];
                for (int i = 0; i < spawnPoints.Length; i++)
                {
                    spawnPoints[i] = FindDeep(root, Names.SpawnBayPrefix + (i + 1));
                }
            }

            _pads.Clear();
            _pads.AddRange(GetComponentsInChildren<FuelStationPad>(true));
            _pumps.Clear();
            _pumps.AddRange(GetComponentsInChildren<GaragePumpPoint>(true));
        }

        public Pose GetSpawnPose(int bayIndex)
        {
            bayIndex = Mathf.Clamp(bayIndex, 0, GarageLayout.BayCount - 1);
            Transform point = spawnPoints != null && bayIndex < spawnPoints.Length ? spawnPoints[bayIndex] : null;
            if (point != null)
            {
                return new Pose(point.position, point.rotation);
            }

            return new Pose(transform.TransformPoint(GarageLayout.BaySpawnLocal(bayIndex)), transform.rotation);
        }

        /// <summary>Spawn pose of the bay whose lateral position is closest to <paramref name="worldPosition"/>.</summary>
        public Pose GetNearestSpawnPose(Vector3 worldPosition)
        {
            return GetSpawnPose(GetNearestBayIndex(worldPosition));
        }

        public int GetNearestBayIndex(Vector3 worldPosition)
        {
            Vector3 local = transform.InverseTransformPoint(worldPosition);
            int best = 0;
            float bestDelta = float.MaxValue;
            for (int i = 0; i < GarageLayout.BayCount; i++)
            {
                float delta = Mathf.Abs(local.x - GarageLayout.BayCenterX(i));
                if (delta < bestDelta)
                {
                    bestDelta = delta;
                    best = i;
                }
            }

            return best;
        }

        public Vector3 GetBayFrontWorld(int bayIndex)
        {
            return transform.TransformPoint(new Vector3(GarageLayout.BayCenterX(bayIndex), 0f, GarageLayout.BayApproachZ - 1f));
        }

        public bool ContainsXZ(Vector3 worldPosition, float margin = 0f)
        {
            Vector3 local = transform.InverseTransformPoint(worldPosition) - GarageLayout.FootprintCenter;
            return Mathf.Abs(local.x) <= GarageLayout.FootprintSize.x * 0.5f + margin
                && Mathf.Abs(local.z) <= GarageLayout.FootprintSize.z * 0.5f + margin;
        }

        public static PlaceableGarage FindNearest(Vector3 worldPosition, float maxDistance = float.MaxValue)
        {
            PlaceableGarage best = null;
            float bestSqr = maxDistance * maxDistance;
            for (int i = 0; i < Instances.Count; i++)
            {
                PlaceableGarage garage = Instances[i];
                if (garage == null)
                {
                    continue;
                }

                float sqr = (garage.transform.TransformPoint(GarageLayout.FootprintCenter) - worldPosition).sqrMagnitude;
                if (sqr <= bestSqr)
                {
                    bestSqr = sqr;
                    best = garage;
                }
            }

            return best;
        }

        public static PlaceableGarage FindById(string id)
        {
            for (int i = 0; i < Instances.Count; i++)
            {
                if (Instances[i] != null && Instances[i].garageId == id)
                {
                    return Instances[i];
                }
            }

            return null;
        }

        /// <summary>Roof landing surface for aircraft: true when <paramref name="world"/> is above a garage helipad.</summary>
        public static bool TryGetHeliSurfaceHeight(Vector3 world, out float surfaceY)
        {
            surfaceY = float.MinValue;
            bool found = false;
            for (int i = 0; i < Instances.Count; i++)
            {
                PlaceableGarage garage = Instances[i];
                if (garage == null || garage.heliSurface == null)
                {
                    continue;
                }

                Vector3 local = garage.heliSurface.InverseTransformPoint(world);
                Vector3 scale = garage.heliSurface.lossyScale;
                float lx = local.x * scale.x;
                float lz = local.z * scale.z;
                if (Mathf.Abs(lx) > garage.heliHalfExtents.x || Mathf.Abs(lz) > garage.heliHalfExtents.y)
                {
                    continue;
                }

                float padY = garage.heliSurface.position.y;
                if (world.y < padY - 1.2f)
                {
                    continue;
                }

                if (padY > surfaceY)
                {
                    surfaceY = padY;
                    found = true;
                }
            }

            return found;
        }

        public void SetPanelState(bool open, FleetVehicle selected)
        {
            PanelOpen = open;
            SelectedVehicle = open ? selected : null;
        }

        public void AddOrder(GarageFuelKind kind, float liters, float pricePerLiter, double total)
        {
            orders.Add(new GarageOrderRecord
            {
                number = nextOrderNumber++,
                utcTicks = DateTime.UtcNow.Ticks,
                fuelKind = (int)kind,
                liters = liters,
                pricePerLiter = pricePerLiter,
                total = total
            });

            const int maxHistory = 200;
            if (orders.Count > maxHistory)
            {
                orders.RemoveRange(0, orders.Count - maxHistory);
            }

            Notify();
        }

        public void Notify()
        {
            Changed?.Invoke(this);
        }

        public GarageInstanceSaveData CaptureSaveData()
        {
            Vector3 p = transform.position;
            Quaternion r = transform.rotation;
            return new GarageInstanceSaveData
            {
                garageId = garageId,
                number = number,
                posX = p.x,
                posY = p.y,
                posZ = p.z,
                rotX = r.x,
                rotY = r.y,
                rotZ = r.z,
                rotW = r.w,
                siloCapacity = groundSilo != null ? groundSilo.CapacityLiters : GarageDieselSilo.DefaultSiloCapacityLiters,
                siloStock = groundSilo != null ? groundSilo.StockLiters : 0f,
                heliCapacity = heliTank != null ? heliTank.CapacityLiters : GarageDieselSilo.DefaultHeliCapacityLiters,
                heliStock = heliTank != null ? heliTank.StockLiters : 0f,
                nextOrderNumber = nextOrderNumber,
                orders = orders.ToArray()
            };
        }

        public void ApplySaveData(GarageInstanceSaveData data)
        {
            if (data == null)
            {
                return;
            }

            garageId = data.garageId;
            number = Mathf.Max(1, data.number);
            if (groundSilo != null)
            {
                groundSilo.SetCapacity(data.siloCapacity > 0f ? data.siloCapacity : GarageDieselSilo.DefaultSiloCapacityLiters);
                groundSilo.SetStock(data.siloStock);
            }

            if (heliTank != null)
            {
                heliTank.SetCapacity(data.heliCapacity > 0f ? data.heliCapacity : GarageDieselSilo.DefaultHeliCapacityLiters);
                heliTank.SetStock(data.heliStock);
            }

            orders.Clear();
            if (data.orders != null)
            {
                orders.AddRange(data.orders);
            }

            nextOrderNumber = Mathf.Max(data.nextOrderNumber, orders.Count > 0 ? orders[orders.Count - 1].number + 1 : 1);
            Notify();
        }

        private static GarageDieselSilo FindTank(Transform root, string nodeName)
        {
            Transform node = FindDeep(root, nodeName);
            return node != null ? node.GetComponent<GarageDieselSilo>() : null;
        }

        public static Transform FindDeep(Transform root, string nodeName)
        {
            if (root == null)
            {
                return null;
            }

            if (root.name == nodeName)
            {
                return root;
            }

            for (int i = 0; i < root.childCount; i++)
            {
                Transform found = FindDeep(root.GetChild(i), nodeName);
                if (found != null)
                {
                    return found;
                }
            }

            return null;
        }
    }
}
