using System;

using BveEx.Extensions;
using BveEx.Extensions.ConductorPatch;
using BveTypes.ClassWrappers;

namespace Lcf100Dt.VehicleExample
{
    /// <summary>
    /// 接管 BVE 车掌的最小实现，思路参考 CASCO 车辆侧示例 / CityOneman：
    /// 以门开关状态为边沿驱动车门，并在关门后推进车站索引；
    /// 若列车仍停在原站再次开门，则把索引退回，避免重复跳站。
    ///
    /// 本示例只负责手动门控；钥匙、门控、门控旁路在 PluginMain 中判断。
    /// LCF100-DT 不监督开门方向，因此左右两侧都允许在停准后打开。
    /// </summary>
    internal sealed class LcfConductor : ConductorBase
    {
        private sealed class DoorSwitchState
        {
            public bool IsSwitchOn;
            public bool IsOpened;
        }

        private static readonly DoorSide[] DoorSides = (DoorSide[])Enum.GetValues(typeof(DoorSide));
        private readonly Action<string> logger;
        private readonly DoorSwitchState[] doorSwitches =
        {
            new DoorSwitchState(),
            new DoorSwitchState(),
        };

        private bool hasStopPositionChecked;
        private bool IsMoving => 5 / 3.6 <= Math.Abs(Original.Location.Speed);

        protected override event EventHandler FixStopPositionRequested;
        protected override event EventHandler StopPositionChecked;
        protected override event EventHandler DoorOpening;
        protected override event EventHandler DepartureSoundPlaying;
        protected override event EventHandler DoorClosing;
        protected override event EventHandler DoorClosed;

        public LcfConductor(Conductor original, Action<string> log = null) : base(original)
        {
            logger = log;
        }

        /// <summary>按当前实际车门状态同步门开关。</summary>
        public void Sync()
        {
            foreach (DoorSide side in DoorSides)
            {
                if (Original.Doors.GetSide(side).IsOpen)
                {
                    OpenDoors(side);
                }
                else
                {
                    CloseDoors(side);
                }
            }
        }

        protected override MethodOverrideMode OnJumped(int stationIndex, bool isDoorClosed)
        {
            bool doorsClosedBefore = Original.Doors.AreAllClosed;
            int indexBefore = Original.Stations.CurrentIndex;
            hasStopPositionChecked = false;

            GoToStationIndex(stationIndex - 1);
            Original.Doors.SetState(DoorState.Close, DoorState.Close);
            CloseDoors(DoorSide.Left);
            CloseDoors(DoorSide.Right);
            doorSwitches[(int)DoorSide.Left].IsOpened = false;
            doorSwitches[(int)DoorSide.Right].IsOpened = false;

            Station currentStation = stationIndex < 0 || Original.Stations.Count <= stationIndex
                ? null
                : Original.Stations[stationIndex] as Station;
            bool hasDoorSide = currentStation != null
                && !currentStation.Pass
                && !(isDoorClosed || doorsClosedBefore)
                && currentStation.DoorSideNumber != 0;
            if (!hasDoorSide)
            {
                GoToStationIndex(stationIndex);
            }
            logger?.Invoke($"OnJumped: target={stationIndex}, isDoorClosed={isDoorClosed}, "
                           + $"doorsClosed={doorsClosedBefore}, index={indexBefore}->{Original.Stations.CurrentIndex}, "
                           + $"doorSide={(currentStation == null ? "null" : currentStation.DoorSideNumber.ToString())}");
            return MethodOverrideMode.SkipOriginal;
        }

        protected override MethodOverrideMode OnDoorStateChanged()
        {
            if (Original.Doors.AreAllClosed && hasStopPositionChecked)
            {
                hasStopPositionChecked = false;
                GoToStationIndex(Original.Stations.CurrentIndex + 1);
                DoorClosed?.Invoke(this, EventArgs.Empty);
            }
            return MethodOverrideMode.SkipOriginal;
        }

        protected override MethodOverrideMode OnTick()
        {
            // 自动通过停车站（与示例插件保持一致）。
            var (_, nextPassStation) = GetStation(1);
            if (nextPassStation != null && (nextPassStation.Pass || nextPassStation.DoorSideNumber == 0))
            {
                var location = Original.Location.Location;
                if ((Math.Abs(Original.Location.Speed) < 0.01f && location >= nextPassStation.MinStopPosition)
                    || location >= nextPassStation.MaxStopPosition)
                {
                    GoToStationIndex(Original.Stations.CurrentIndex + 1);
                }
            }

            var (nextStationIndex, nextStation) = GetStation(1);
            foreach (DoorSide side in DoorSides)
            {
                DoorSwitchState doorSwitch = doorSwitches[(int)side];
                SideDoorSet sideDoors = Original.Doors.GetSide(side);
                if (doorSwitch.IsSwitchOn && !IsMoving)
                {
                    if (!doorSwitch.IsOpened)
                    {
                        // LCF100-DT 不监督开门方向：只要已停准，任意一侧都按请求打开；
                        // 不再要求 nextStation.DoorSideNumber 与 side 一致。
                        if (nextStation != null && IsNearestStation(nextStationIndex))
                        {
                            OpenAt(nextStation, side, !hasStopPositionChecked);
                        }
                        else
                        {
                            sideDoors.OpenDoors();
                            DoorOpening?.Invoke(this, EventArgs.Empty);
                        }
                        doorSwitch.IsOpened = true;
                    }
                }
                else
                {
                    if (doorSwitch.IsOpened)
                    {
                        if (nextStation != null
                            && IsNearestStation(nextStationIndex)
                            && nextStation.DoorSideNumber == (int)side * 2 - 1)
                        {
                            sideDoors.CloseDoors(nextStation.StuckInDoorMilliseconds);
                            DoorClosing?.Invoke(this, EventArgs.Empty);
                        }
                        else
                        {
                            sideDoors.CloseDoors(nextStation?.StuckInDoorMilliseconds ?? 0);
                        }
                        doorSwitch.IsOpened = false;
                    }
                }
            }

            return MethodOverrideMode.SkipOriginal;
        }

        public void OpenDoors(DoorSide side)
        {
            doorSwitches[(int)side].IsSwitchOn = true;
        }

        public void CloseDoors(DoorSide side)
        {
            doorSwitches[(int)side].IsSwitchOn = false;
        }

        private void OpenAt(Station station, DoorSide side, bool isFirstTime)
        {
            hasStopPositionChecked = true;
            if (isFirstTime)
            {
                StopPositionChecked?.Invoke(this, EventArgs.Empty);
            }
            Original.Doors.GetSide(side).OpenDoors();
            DoorOpening?.Invoke(this, EventArgs.Empty);
            logger?.Invoke($"OpenAt: side={(int)side}, station={station.Name}, first={isFirstTime}");
        }

        private (int Index, Station Station) GetStation(int indexDelta)
        {
            int index = Original.Stations.CurrentIndex + indexDelta;
            if (index < 0 || Original.Stations.Count <= index) return (-1, null);
            return (index, Original.Stations[index] as Station);
        }

        private bool IsNearestStation(int index)
        {
            if (index < 0 || Original.Stations.Count <= index) return false;
            var station = Original.Stations[index] as Station;
            if (station == null) return false;

            var previousStation = index == 0 ? null : Original.Stations[index - 1] as Station;
            var nextStation = Original.Stations.Count <= index + 1
                ? null
                : Original.Stations[index + 1] as Station;

            double min = previousStation == null
                ? double.MinValue
                : station.MinStopPosition - (station.MinStopPosition - previousStation.MaxStopPosition) / 2;
            double max = nextStation == null
                ? double.MaxValue
                : station.MaxStopPosition + (nextStation.MinStopPosition - station.MaxStopPosition) / 2;
            double location = Original.Location.Location;
            return min <= location && location <= max;
        }

        private void GoToStationIndex(int index)
        {
            if (index < -1 || index >= Original.Stations.Count) return;
            Original.Stations.GoToByIndex(index);
        }
    }
}
