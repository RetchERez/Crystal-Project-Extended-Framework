namespace FixtureLibrary
{
    public sealed class Helper
    {
        private Helper() { throw new System.Exception("Helper must not be instantiated by the runtime"); }
        public static string Message() { return "helper-executed"; }
    }
}
