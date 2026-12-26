using System.Reflection;
using System.Runtime.Serialization;
using Egov.Integrations.MSign.Soap;

namespace MSignEmulator.Tests;

/// <summary>Compares the emulator's data contracts, field by field, with those of the official client.</summary>
public sealed class ContractParityTests
{
    public static TheoryData<string> TypeNames =>
        [.. typeof(IMSignSoapClient).Assembly.GetExportedTypes().Where(IsDataContract).Select(t => t.Name)];

    [Theory]
    [MemberData(nameof(TypeNames))]
    public void Data_contract_matches_the_official_client(string name)
    {
        var official = typeof(IMSignSoapClient).Assembly.GetExportedTypes().Single(t => t.Name == name);
        var ours = typeof(MSignService).Assembly.GetExportedTypes().Single(t => t.Name == name && IsDataContract(t));

        Assert.Equal(
            official.GetCustomAttribute<DataContractAttribute>()!.Namespace,
            ours.GetCustomAttribute<DataContractAttribute>()!.Namespace);
        Assert.Equal(Members(official), Members(ours));
    }

    private static bool IsDataContract(Type type) => type.IsDefined(typeof(DataContractAttribute));

    private static string[] Members(Type type) => type.IsEnum
        ? [.. Enum.GetNames(type).Select(n => $"{n} = {(int)Enum.Parse(type, n)}")]
        : [.. from property in type.GetProperties()
              let member = property.GetCustomAttribute<DataMemberAttribute>()
              where member != null
              orderby property.Name
              select $"{property.Name}: {property.PropertyType}, required {member.IsRequired}, emit default {member.EmitDefaultValue}"
                  .Replace(type.Namespace + ".", "")];
}
