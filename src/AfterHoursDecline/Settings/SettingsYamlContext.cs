using YamlDotNet.Serialization;

namespace AfterHoursDecline.Settings;

[YamlStaticContext]
[YamlSerializable(typeof(SettingsDocument))]
[YamlSerializable(typeof(AllowDto))]
[YamlSerializable(typeof(ConnectionDto))]
internal sealed partial class SettingsYamlContext : StaticContext
{
}
