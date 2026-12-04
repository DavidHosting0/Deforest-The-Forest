using System.Collections.Generic;
using UnityEngine;

namespace DeForest.Factory
{
    /// <summary>
    /// Geometry of machine input/output ports plus belt auto-linking and placement snapping.
    /// Every machine has an InputPort on its local -X side and an OutputPort on local +X;
    /// material flows along the machine's local +X axis. A belt runs along its local +Z axis.
    /// </summary>
    public static class FactoryPorts
    {
        /// <summary>Max horizontal distance between a belt end and a port to link them.</summary>
        public const float LinkRadius = 1.15f;
        public const float LinkMaxHeightDelta = 1.6f;
        public const float MinDirectionDot = 0.5f;
        public const float BeltSnapRadius = 3.2f;
        public const float MachineSnapRadius = 4.5f;

        public static Vector3 FlowDirection(Transform machine)
        {
            Vector3 d = machine.right;
            d.y = 0f;
            return d.sqrMagnitude > 0.0001f ? d.normalized : Vector3.right;
        }

        public static bool TryGetPort(Transform machine, bool input, out Vector3 position)
        {
            position = default;
            if (machine == null)
            {
                return false;
            }

            Transform port = machine.Find(input
                ? FactoryMachineVisualFactory.InputPortName
                : FactoryMachineVisualFactory.OutputPortName);
            if (port == null)
            {
                return false;
            }

            position = port.position;
            return true;
        }

        public static bool IsOutputBeltLinked(ProcessingMachine machine, IReadOnlyList<ConveyorLine> belts)
        {
            for (int i = 0; i < belts.Count; i++)
            {
                if (belts[i] != null && belts[i].InputMachine == machine)
                {
                    return true;
                }
            }

            return false;
        }

        public static bool IsInputBeltLinked(ProcessingMachine machine, IReadOnlyList<ConveyorLine> belts)
        {
            for (int i = 0; i < belts.Count; i++)
            {
                if (belts[i] != null && belts[i].OutputMachine == machine)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>Idempotent: links every unlinked belt end / start that sits at a machine port or another belt.</summary>
        public static int AutoLinkAll(IReadOnlyList<ProcessingMachine> machines, IReadOnlyList<ConveyorLine> belts)
        {
            int links = 0;
            for (int b = 0; b < belts.Count; b++)
            {
                ConveyorLine belt = belts[b];
                if (belt == null)
                {
                    continue;
                }

                Vector3 start = belt.PathStart;
                Vector3 end = belt.PathEnd;
                Vector3 dir = end - start;
                dir.y = 0f;
                if (dir.sqrMagnitude < 0.0001f)
                {
                    continue;
                }

                dir.Normalize();

                if (belt.OutputMachine == null)
                {
                    ProcessingMachine target = FindMachineAtPort(machines, end, dir, input: true);
                    if (target != null)
                    {
                        belt.LinkOutputMachine(target);
                        links++;
                    }
                }

                if (belt.InputMachine == null)
                {
                    ProcessingMachine source = FindMachineAtPort(machines, start, dir, input: false);
                    if (source != null && !IsOutputBeltLinked(source, belts))
                    {
                        belt.LinkInputMachine(source);
                        links++;
                    }
                }

                if (belt.NextBelt == null && belt.OutputMachine == null)
                {
                    ConveyorLine next = FindBeltStartingAt(belts, belt, end, dir);
                    if (next != null)
                    {
                        belt.LinkNextBelt(next);
                        links++;
                    }
                }
            }

            return links;
        }

        private static ProcessingMachine FindMachineAtPort(
            IReadOnlyList<ProcessingMachine> machines,
            Vector3 point,
            Vector3 beltDir,
            bool input)
        {
            ProcessingMachine best = null;
            float bestDist = LinkRadius;
            for (int i = 0; i < machines.Count; i++)
            {
                ProcessingMachine m = machines[i];
                if (m == null || (input && m.IsAutoSeller == false && m.Recipe == null))
                {
                    continue;
                }

                if (!TryGetPort(m.transform, input, out Vector3 port))
                {
                    continue;
                }

                if (Mathf.Abs(port.y - point.y) > LinkMaxHeightDelta)
                {
                    continue;
                }

                if (Vector3.Dot(beltDir, FlowDirection(m.transform)) < MinDirectionDot)
                {
                    continue;
                }

                float dist = HorizontalDistance(port, point);
                if (dist < bestDist)
                {
                    bestDist = dist;
                    best = m;
                }
            }

            return best;
        }

        private static ConveyorLine FindBeltStartingAt(
            IReadOnlyList<ConveyorLine> belts,
            ConveyorLine self,
            Vector3 point,
            Vector3 dir)
        {
            ConveyorLine best = null;
            float bestDist = LinkRadius * 0.6f;
            for (int i = 0; i < belts.Count; i++)
            {
                ConveyorLine other = belts[i];
                if (other == null || other == self)
                {
                    continue;
                }

                Vector3 oStart = other.PathStart;
                Vector3 oDir = other.PathEnd - oStart;
                oDir.y = 0f;
                if (oDir.sqrMagnitude < 0.0001f || Vector3.Dot(oDir.normalized, dir) < 0.3f)
                {
                    continue;
                }

                float dist = HorizontalDistance(oStart, point);
                if (dist < bestDist)
                {
                    bestDist = dist;
                    best = other;
                }
            }

            return best;
        }

        public static float HorizontalDistance(Vector3 a, Vector3 b)
        {
            float dx = a.x - b.x;
            float dz = a.z - b.z;
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        /// <summary>Belt ghost: snap so its start sits on a free machine output / belt end, or its end on a free input / belt start.</summary>
        public static bool TrySnapBelt(
            Transform ghost,
            IReadOnlyList<ProcessingMachine> machines,
            IReadOnlyList<ConveyorLine> belts,
            Vector3 aimPoint,
            ref Vector3 position,
            ref float yaw)
        {
            if (!TryGetGhostBeltEnds(ghost, out Vector3 startLocal, out Vector3 endLocal) ||
                Mathf.Abs(startLocal.x) > 0.05f || Mathf.Abs(endLocal.x) > 0.05f)
            {
                return false;
            }

            const float yawOffset = 0f;
            float halfLen = (endLocal.z - startLocal.z) * 0.5f;
            float bestDist = BeltSnapRadius;
            bool found = false;
            Vector3 bestPos = position;
            float bestYaw = yaw;

            for (int i = 0; i < machines.Count; i++)
            {
                ProcessingMachine m = machines[i];
                if (m == null)
                {
                    continue;
                }

                Vector3 dir = FlowDirection(m.transform);
                if (TryGetPort(m.transform, false, out Vector3 outPort) && !IsOutputBeltLinked(m, belts))
                {
                    Consider(outPort + dir * halfLen, dir, aimPoint, ref bestDist, ref bestPos, ref bestYaw, ref found, yawOffset);
                }

                if (TryGetPort(m.transform, true, out Vector3 inPort) && !IsInputBeltLinked(m, belts))
                {
                    Consider(inPort - dir * halfLen, dir, aimPoint, ref bestDist, ref bestPos, ref bestYaw, ref found, yawOffset);
                }
            }

            for (int i = 0; i < belts.Count; i++)
            {
                ConveyorLine other = belts[i];
                if (other == null)
                {
                    continue;
                }

                Vector3 oStart = other.PathStart;
                Vector3 oEnd = other.PathEnd;
                Vector3 dir = oEnd - oStart;
                dir.y = 0f;
                if (dir.sqrMagnitude < 0.0001f)
                {
                    continue;
                }

                dir.Normalize();
                if (other.OutputMachine == null && other.NextBelt == null)
                {
                    Consider(oEnd + dir * halfLen, dir, aimPoint, ref bestDist, ref bestPos, ref bestYaw, ref found, yawOffset);
                }

                if (other.InputMachine == null && !IsBeltFed(belts, other))
                {
                    Consider(oStart - dir * halfLen, dir, aimPoint, ref bestDist, ref bestPos, ref bestYaw, ref found, yawOffset);
                }
            }

            if (!found)
            {
                return false;
            }

            bestPos.y = position.y;
            position = bestPos;
            yaw = bestYaw;
            return true;
        }

        /// <summary>Machine ghost: snap so its input meets a free belt end or its output meets a free belt start.</summary>
        public static bool TrySnapMachine(
            string machineId,
            IReadOnlyList<ConveyorLine> belts,
            Vector3 aimPoint,
            ref Vector3 position,
            ref float yaw)
        {
            const float yawOffset = -90f;
            float half = FactoryMachineVisualFactory.FootprintFor(machineId).portHalfSpan;
            float bestDist = MachineSnapRadius;
            bool found = false;
            Vector3 bestPos = position;
            float bestYaw = yaw;

            for (int i = 0; i < belts.Count; i++)
            {
                ConveyorLine belt = belts[i];
                if (belt == null)
                {
                    continue;
                }

                Vector3 start = belt.PathStart;
                Vector3 end = belt.PathEnd;
                Vector3 dir = end - start;
                dir.y = 0f;
                if (dir.sqrMagnitude < 0.0001f)
                {
                    continue;
                }

                dir.Normalize();
                if (belt.OutputMachine == null && belt.NextBelt == null)
                {
                    Consider(end + dir * half, dir, aimPoint, ref bestDist, ref bestPos, ref bestYaw, ref found, yawOffset);
                }

                if (belt.InputMachine == null && !IsBeltFed(belts, belt))
                {
                    Consider(start - dir * half, dir, aimPoint, ref bestDist, ref bestPos, ref bestYaw, ref found, yawOffset);
                }
            }

            if (!found)
            {
                return false;
            }

            bestPos.y = position.y;
            position = bestPos;
            yaw = bestYaw;
            return true;
        }

        private static bool IsBeltFed(IReadOnlyList<ConveyorLine> belts, ConveyorLine target)
        {
            for (int i = 0; i < belts.Count; i++)
            {
                if (belts[i] != null && belts[i] != target && belts[i].NextBelt == target)
                {
                    return true;
                }
            }

            return false;
        }

        private static void Consider(
            Vector3 candidate,
            Vector3 flowDir,
            Vector3 aimPoint,
            ref float bestDist,
            ref Vector3 bestPos,
            ref float bestYaw,
            ref bool found,
            float yawOffset)
        {
            float dist = HorizontalDistance(candidate, aimPoint);
            if (dist >= bestDist)
            {
                return;
            }

            bestDist = dist;
            bestPos = candidate;
            bestYaw = Quaternion.LookRotation(flowDir, Vector3.up).eulerAngles.y + yawOffset;
            found = true;
        }

        private static bool TryGetGhostBeltEnds(Transform ghost, out Vector3 startLocal, out Vector3 endLocal)
        {
            startLocal = default;
            endLocal = default;
            if (ghost == null)
            {
                return false;
            }

            Transform a = ghost.Find("WaypointA");
            Transform b = ghost.Find("WaypointB");
            Transform c = ghost.Find("WaypointC");
            if (a == null || b == null || c != null)
            {
                return false;
            }

            startLocal = ghost.InverseTransformPoint(a.position);
            endLocal = ghost.InverseTransformPoint(b.position);
            return true;
        }
    }
}
