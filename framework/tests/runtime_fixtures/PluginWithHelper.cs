using ExtendedFramework;
namespace Example
{
    public sealed class WithHelper : IExtendedMod
    {
        public void Initialize(IModContext context)
        {
            string value = FixtureLibrary.Helper.Message();
            context.Log("HELPER:" + value);
            var field = context.GameAssembly.GetType("Program").GetField("Value");
            field.SetValue(null, (string)field.GetValue(null) + "|" + value);
        }
    }
}
