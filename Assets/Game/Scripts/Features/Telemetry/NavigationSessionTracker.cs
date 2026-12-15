using System;
using UnityEngine;

namespace Game.Features.Telemetry
{
    /// <summary>
    /// Turns what the guidance overlay sees into trip events: a start (new session id), then one arrival or one
    /// cancellation. Walked distance is summed from camera positions; a jump larger than a step (relocalization, a GPS
    /// correction of the AR origin) is not counted. Pure, so EditMode tests drive it with a fake clock.
    /// </summary>
    public sealed class NavigationSessionTracker
    {
        /// <summary>An arrival this soon after the start only counts once the HUD has shown "not arrived" at least once.</summary>
        public const double MinSecondsBeforeArrival = 3d;

        /// <summary>Camera moves longer than this between two samples are treated as a jump, not as walking.</summary>
        public const float MaxStepMeters = 3f;

        private readonly Action<NavigationLogEntry> sink;
        private readonly Func<double> clock;
        private readonly Func<string> newSessionId;

        private double startedAt;
        private bool sawNotArrived;
        private Vector3? lastPosition;

        public NavigationSessionTracker(Action<NavigationLogEntry> sink, Func<double> clock, Func<string> newSessionId = null)
        {
            this.sink = sink;
            this.clock = clock;
            this.newSessionId = newSessionId ?? (() => Guid.NewGuid().ToString("D"));
        }

        public bool Active { get; private set; }

        public string SessionId { get; private set; }

        public string DestinationName { get; private set; }

        public string BuildingId { get; private set; }

        public string RoomId { get; private set; }

        public double WalkedMeters { get; private set; }

        /// <summary>A trip begins. A trip still running is cancelled first (the user changed destination).</summary>
        public void Start(string destinationName, string buildingId, string roomId)
        {
            if (Active)
            {
                Cancel();
            }

            Active = true;
            SessionId = newSessionId();
            DestinationName = destinationName;
            BuildingId = buildingId;
            RoomId = roomId;
            WalkedMeters = 0d;
            lastPosition = null;
            sawNotArrived = false;
            startedAt = clock();
            Emit(NavigationLogEntry.NavigationStart, false);
        }

        /// <summary>Feeds the HUD's "arrived" flag; the first arrival of a running trip ends it.</summary>
        public void UpdateArrived(bool arrived)
        {
            if (!Active)
            {
                return;
            }

            if (!arrived)
            {
                sawNotArrived = true;
                return;
            }

            if (!sawNotArrived && clock() - startedAt < MinSecondsBeforeArrival)
            {
                return; // the state from the previous trip, not this one
            }

            Emit(NavigationLogEntry.NavigationArrive, true);
            Active = false;
        }

        /// <summary>The user stopped before arriving. Does nothing without a running trip.</summary>
        public void Cancel()
        {
            if (!Active)
            {
                return;
            }

            Emit(NavigationLogEntry.NavigationCancel, true);
            Active = false;
        }

        /// <summary>Adds the horizontal distance from the previous camera position while a trip runs.</summary>
        public void SamplePosition(Vector3 position)
        {
            if (!Active)
            {
                return;
            }

            if (lastPosition.HasValue)
            {
                Vector3 delta = position - lastPosition.Value;
                delta.y = 0f;
                float step = delta.magnitude;
                if (step <= MaxStepMeters)
                {
                    WalkedMeters += step;
                }
            }

            lastPosition = position;
        }

        private void Emit(string eventType, bool withProgress)
        {
            var entry = new NavigationLogEntry
            {
                EventType = eventType,
                SessionId = SessionId,
                DestinationName = DestinationName,
                BuildingId = BuildingId,
                RoomId = RoomId,
            };

            if (withProgress)
            {
                entry.DurationSeconds = Math.Max(0d, clock() - startedAt);
                entry.DistanceMeters = WalkedMeters > 0.5d ? Math.Round(WalkedMeters, 1) : (double?)null;
            }

            sink?.Invoke(entry);
        }
    }
}
