namespace ServiceImplementation.FirebaseAnalyticTracker
{
    using System.Text.RegularExpressions;

    /// <summary>
    /// Methods for checking names on events and parameters
    /// </summary>
    public static class FirebaseExtension
    {
        private static readonly Regex Reg = new Regex("^[a-zA-Z0-9_]+$");

        /// <summary>
        /// Based on the firebase analytics names requirements
        /// https://firebase.google.com/docs/reference/cpp/group/event-names
        /// </summary>
        /// <param name="str"></param>
        /// <param name="error"></param>
        /// <returns></returns>
        public static bool IsNameValid(this string str, out string error)
        {
            error = null;
            if (str == null)
            {
                error = "Name is null";
                return false;
            }

            if (str.Length > 40)
                error = "Name too long";

            if (!char.IsLetter(str[0]))
                error += "\nName must start with a letter";

            if (!Reg.IsMatch(str))
                error += "\nName contains invalid characters";

            if (str.StartsWith("firebase_") || str.StartsWith("google_") || str.StartsWith("ga_"))
                error += "\nName starts with reserved prefix from google";

            return string.IsNullOrEmpty(error);
        }

        private const int MaxUserPropertyLength = 36;

        /// <summary>
        /// The text of a user property: a string as it is (JSON would put quotes around it), a bool as 1 / 0, a number with a dot,
        /// cut at the 36 characters Firebase keeps.
        /// </summary>
        public static string ToUserPropertyValue(this object value)
        {
            var text = value switch
            {
                null                     => string.Empty,
                string plain             => plain,
                bool flag                => flag ? "1" : "0",
                System.IFormattable number => number.ToString(null, System.Globalization.CultureInfo.InvariantCulture),
                _                        => Newtonsoft.Json.JsonConvert.SerializeObject(value),
            };
            return text.Length <= MaxUserPropertyLength ? text : text.Substring(0, MaxUserPropertyLength);
        }

        /// <summary>
        /// Based on the firebase analytics parameter values requirments
        /// https://firebase.google.com/docs/reference/cpp/group/parameter-names
        /// </summary>
        /// <param name="obj"></param>
        /// <returns></returns>
        public static bool IsParameterValueValid(this object obj, out string error)
        {
            error = null;
            if (obj == null)
            {
                error = "Parameter is null";
                return false;
            }

            string str = obj.ToString();
            if (str.Length <= 100) return true;

            error = "Parameter too long";
            return false;
        }
    }
}
