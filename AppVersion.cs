using System.Reflection;

namespace InterviewCorgi
{
    public static class AppVersion
    {
        public static readonly string Label = ReadLabel();
        public static string ProductName { get { return "面试小柯基 " + Label; } }

        private static string ReadLabel()
        {
            var value = (AssemblyInformationalVersionAttribute)System.Attribute.GetCustomAttribute(
                typeof(AppVersion).Assembly, typeof(AssemblyInformationalVersionAttribute));
            return value == null ? "开发版" : value.InformationalVersion;
        }
    }
}
