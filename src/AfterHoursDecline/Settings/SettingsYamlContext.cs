using YamlDotNet.Serialization;

namespace AfterHoursDecline.Settings;

[YamlStaticContext]
[YamlSerializable(typeof(SettingsLoader.SettingsDto))]
[YamlSerializable(typeof(SettingsLoader.AllowDto))]
internal sealed partial class SettingsYamlContext : StaticContext
{
}
