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
    }
}