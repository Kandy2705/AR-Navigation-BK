using System;

namespace Game.Features.Telemetry
{
    /// <summary>
    /// Decides when a typed search counts as one "Search" event: when the user submits it, or when the text has stayed
    /// the same for <see cref="DelaySeconds"/>. Blank text and the query logged last are never sent again, so typing
    /// "b", "b9" sends one search for "b9". Pure; the screen passes its clock.
    /// </summary>
    public sealed class SearchLogDebouncer
    {
        public const double DefaultDelaySeconds = 1.5d;

        private readonly Action<string> onSearch;
        private string pending;
        private double changedAt;
        private string lastLogged;

        public SearchLogDebouncer(Action<string> onSearch, double delaySeconds = DefaultDelaySeconds)
        {
            this.onSearch = onSearch;
            DelaySeconds = delaySeconds;
        }

        public double DelaySeconds { get; }

        public void Change(string query, double now)
        {
            pending = Normalize(query);
            changedAt = now;
        }

        /// <summary>Call every frame (or so): sends the pending query once it has been still long enough.</summary>
        public void Tick(double now)
        {
            if (pending != null && now - changedAt >= DelaySeconds)
            {
                Flush();
            }
        }

        /// <summary>The query was submitted (enter, or a result was tapped): sends it now.</summary>
        public void Submit(string query)
        {
            pending = Normalize(query);
            Flush();
        }

        /// <summary>The screen closed: a pending query is dropped and the next visit starts afresh.</summary>
        public void Reset()
        {
            pending = null;
            lastLogged = null;
        }

        private void Flush()
        {
            string query = pending;
            pending = null;
            if (string.IsNullOrEmpty(query) || string.Equals(query, lastLogged, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            lastLogged = query;
            onSearch?.Invoke(query);
        }

        private static string Normalize(string query)
        {
            return string.IsNullOrWhiteSpace(query) ? string.Empty : query.Trim();
        }
    }
}
