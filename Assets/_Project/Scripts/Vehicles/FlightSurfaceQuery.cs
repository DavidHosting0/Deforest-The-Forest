using UnityEngine;
using DeforestTheForest.GarageSystem;
using DeforestTheForest.World;

namespace DeforestTheForest.Vehicles
{
    /// <summary>
    /// Height an aircraft can rest on at a world position: the terrain, or a garage roof helipad when the aircraft is above it.
    /// Lets the Skycrane land and park on the placeable garage roof without touching the terrain system.
    /// </summary>
    public static class FlightSurfaceQuery
    {
        public static float GetSurfaceHeight(Vector3 position)
        {
            float ground = WorldTerrainQuery.GetGroundHeight(position.x, position.z);
            if (PlaceableGarage.TryGetHeliSurfaceHeight(position, out float padY) && padY > ground)
            {
                return padY;
            }

            return ground;
        }
    }
}
