using System;
using System.Collections.Generic;
using UnityEngine;

namespace Game.Features.Home
{
    /// <summary>
    /// Connects the app shell's AR page (<see cref="ArHudUI"/>, AppShell scene) with the guidance overlay
    /// (<see cref="NavigationHudUI"/>, B9 navigation scene). The two live in different scenes, so neither holds a
    /// reference to the other: the HUD publishes the destination, the AR page asks to clear the route, and the
    /// HUD hides while another app page covers the camera.
    /// </summary>
    public static class ArNavigationBridge
    {
        /// <summary>True while an AR page exists (the app shell is running), false when the B9 scene runs on its own.</summary>
        public static bool ShellAttached { get; private set; }

        public static bool ArPageVisible { get; private set; }

        /// <summary>Room or place being guided to; empty without an active route.</summary>
        public static string Destination { get; private set; } = string.Empty;

        /// <summary>The guidance overlay shows on its own, or inside the shell while the AR page is open.</summary>
        public static bool HudVisible => !ShellAttached || ArPageVisible;

        /// <summary>Raised when <see cref="ShellAttached"/> or <see cref="ArPageVisible"/> changes.</summary>
        public static event Action VisibilityChanged;

        public static event Action<string> DestinationChanged;

        /// <summary>The AR page's "Xóa chỉ đường" was tapped: the navigation scene stops guiding.</summary>
        public static event Action ClearRouteRequested;

        private static IReadOnlyList<string> destinationChoices = Array.Empty<string>();

        /// <summary>The guidance overlay's destination labels ("[Ngoài] Tòa B9"…); empty until the navigation scene runs.</summary>
        public static IReadOnlyList<string> DestinationChoices => destinationChoices;

        /// <summary>A destination an app page asked to guide to (route history, events, place search), not yet taken.</summary>
        public static string PendingNavigation { get; private set; }

        private static float pendingRequestedAt;

        /// <summary>Seconds since <see cref="PendingNavigation"/> was asked for (unscaled real time).</summary>
        public static float PendingNavigationAge => Time.realtimeSinceStartup - pendingRequestedAt;

        /// <summary>True while the guidance overlay shows a popup or picker above the app canvas.</summary>
        public static bool HudOverlayOpen { get; private set; }

        public static event Action DestinationChoicesChanged;

        /// <summary>Raised by <see cref="RequestNavigation"/>; the guidance overlay takes the request.</summary>
        public static event Action NavigationRequested;

        /// <summary>The user reached a destination: (destination name, building id or null).</summary>
        public static event Action<string, string> Arrived;

        public static void PublishDestinationChoices(IReadOnlyList<string> choices)
        {
            IReadOnlyList<string> next = choices ?? Array.Empty<string>();
            if (SameChoices(destinationChoices, next))
            {
                return;
            }

            destinationChoices = new List<string>(next);
            DestinationChoicesChanged?.Invoke();
        }

        /// <summary>Asks the guidance overlay to start guiding to <paramref name="choiceLabel"/> (kept until it is taken).</summary>
        public static void RequestNavigation(string choiceLabel)
        {
            if (string.IsNullOrWhiteSpace(choiceLabel))
            {
                return;
            }

            PendingNavigation = choiceLabel;
            pendingRequestedAt = Time.realtimeSinceStartup;
            NavigationRequested?.Invoke();
        }

        /// <summary>The pending request, forgotten once read; null when there is none.</summary>
        public static string TakePendingNavigation()
        {
            string pending = PendingNavigation;
            PendingNavigation = null;
            return pending;
        }

        public static void ReportArrival(string destinationName, string buildingId)
        {
            Arrived?.Invoke(destinationName, buildingId);
        }

        public static void SetHudOverlayOpen(bool open)
        {
            HudOverlayOpen = open;
        }

        public static void AttachShell()
        {
            if (ShellAttached)
            {
                return;
            }

            ShellAttached = true;
            VisibilityChanged?.Invoke();
        }

        public static void DetachShell()
        {
            if (!ShellAttached && !ArPageVisible)
            {
                return;
            }

            ShellAttached = false;
            ArPageVisible = false;
            VisibilityChanged?.Invoke();
        }

        public static void SetArPageVisible(bool visible)
        {
            if (ArPageVisible == visible)
            {
                return;
            }

            ArPageVisible = visible;
            VisibilityChanged?.Invoke();
        }

        public static void PublishDestination(string destination)
        {
            string value = destination?.Trim() ?? string.Empty;
            if (value == Destination)
            {
                return;
            }

            Destination = value;
            DestinationChanged?.Invoke(value);
        }

        public static void RequestClearRoute()
        {
            ClearRouteRequested?.Invoke();
        }

        /// <summary>Forgets the state and every listener (tests, and entering Play mode without a domain reload).</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        public static void Reset()
        {
            ShellAttached = false;
            ArPageVisible = false;
            Destination = string.Empty;
            VisibilityChanged = null;
            DestinationChanged = null;
            ClearRouteRequested = null;
            destinationChoices = Array.Empty<string>();
            PendingNavigation = null;
            HudOverlayOpen = false;
            DestinationChoicesChanged = null;
            NavigationRequested = null;
            Arrived = null;
        }

        private static bool SameChoices(IReadOnlyList<string> left, IReadOnlyList<string> right)
        {
            if (left.Count != right.Count)
            {
                return false;
            }

            for (int i = 0; i < left.Count; i++)
            {
                if (!string.Equals(left[i], right[i], StringComparison.Ordinal))
                {
                    return false;
                }
            }

            return true;
        }
    }
}
