using System.Globalization;

namespace KatanaLoader
{
    /// <summary>The program speaks English and Polish. Both versions stand side by side where they are used.</summary>
    static class Text
    {
        public static bool Polish = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "pl";

        public static string Say(string english, string polish)
        {
            return Polish ? polish : english;
        }

        /// <summary>2.6 in English, 2,6 in Polish.</summary>
        public static string Decimal(double number, string format = "0.0")
        {
            string text = number.ToString(format, CultureInfo.InvariantCulture);
            return Polish ? text.Replace('.', ',') : text;
        }
    }
}
