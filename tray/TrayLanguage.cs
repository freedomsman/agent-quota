namespace AgentQuota
{
    internal static class TrayLanguage
    {
        private const string English = "en";
        private const string Chinese = "zh-CN";

        private static string current = English;

        public static string Current { get { return current; } }
        public static string Alternate { get { return Current == Chinese ? English : Chinese; } }

        public static bool Apply(string value)
        {
            if ((value != English && value != Chinese) || value == Current) return false;
            current = value;
            return true;
        }

        public static string Text(string english, string chinese)
        {
            return Current == Chinese ? chinese : english;
        }
    }
}
