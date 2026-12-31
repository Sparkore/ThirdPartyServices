namespace Core.AnalyticServices.Data
{
    using System;
    using System.Collections.Generic;

    public class AnalyticsEventCustomizationConfig
    {
        public HashSet<Type>              IgnoreEvents    { get; set; } = new();
        public HashSet<string>            IncludeEvents   { get; set; } = new();
        public Dictionary<string, string> CustomEventKeys { get; set; } = new();

        /// <summary>
        /// The user properties (snake_case names) sent to Firebase; empty = all. A Firebase project keeps 25 at most and never gives a
        /// name back, so a game with its own list keeps the device and install properties of <see cref="UserProperties"/> out with it.
        /// </summary>
        public HashSet<string> IncludeUserProperties { get; set; } = new();

        /// <summary>
        /// AppsFlyer gets only the <see cref="IAppsflyerEvent"/>s, ad revenue and purchases, and no user properties. Off = every event and
        /// property of the game goes there too. Set it before the first event is tracked.
        /// </summary>
        public bool AppsflyerOwnEventsOnly { get; set; }
    }
}