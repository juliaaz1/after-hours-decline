using YamlDotNet.Serialization;

namespace AfterHoursDecline.Settings;

[YamlStaticContext]
[YamlSerializable(typeof(SettingsDocument))]
[YamlSerializable(typeof(AllowDto))]
[YamlSerializable(typeof(UnavailableDto))]
[YamlSerializable(typeof(List<UnavailableDto>))]
[YamlSerializable(typeof(ConnectionDto))]
internal sealed partial class SettingsYamlContext : StaticContext
{
}
