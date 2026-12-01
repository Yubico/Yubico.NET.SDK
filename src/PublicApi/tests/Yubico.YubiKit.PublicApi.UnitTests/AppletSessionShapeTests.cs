using System.Reflection;
using Yubico.YubiKit.Core.Abstractions;
using Yubico.YubiKit.Core.Devices;
using Yubico.YubiKit.Core.Sessions;
using Yubico.YubiKit.Ctap2;
using Yubico.YubiKit.Management;
using Yubico.YubiKit.Oath;
using Yubico.YubiKit.OpenPgp;
using Yubico.YubiKit.Piv;
using Yubico.YubiKit.SecurityDomain;
using Yubico.YubiKit.YubiHsm;
using Yubico.YubiKit.YubiOtp;

namespace Yubico.YubiKit.PublicApi.UnitTests;

public sealed class AppletSessionShapeTests
{
    [Fact]
    public void FeatureQueriesArePublic_WhileEnforcementIsProtectedSessionMachinery()
    {
        Assert.NotNull(typeof(IApplicationSession).GetMethod(nameof(IApplicationSession.IsSupported)));
        Assert.Null(typeof(IApplicationSession).GetMethod("EnsureSupports"));
        Assert.Null(typeof(ApplicationSession).GetMethod("EnsureSupports", BindingFlags.Public | BindingFlags.Instance));
        var enforcement = typeof(ApplicationSession).GetMethod("EnsureSupports", BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.NotNull(enforcement);
        Assert.True(enforcement.IsFamily);
    }

    internal static readonly (Type Session, Type Contract, string FactoryName)[] Sessions =
    [
        (typeof(ManagementSession), typeof(IManagementSession), "CreateManagementSessionAsync"),
        (typeof(PivSession), typeof(IPivSession), "CreatePivSessionAsync"),
        (typeof(Ctap2Session), typeof(ICtap2Session), "CreateCtap2SessionAsync"),
        (typeof(OathSession), typeof(IOathSession), "CreateOathSessionAsync"),
        (typeof(OpenPgpSession), typeof(IOpenPgpSession), "CreateOpenPgpSessionAsync"),
        (typeof(SecurityDomainSession), typeof(ISecurityDomainSession), "CreateSecurityDomainSessionAsync"),
        (typeof(YubiOtpSession), typeof(IYubiOtpSession), "CreateYubiOtpSessionAsync"),
        (typeof(HsmAuthSession), typeof(IHsmAuthSession), "CreateHsmAuthSessionAsync")
    ];

    [Fact]
    public void AppletSessions_AreSealedAndImplementCompletePublicContracts()
    {
        var violations = new List<string>();

        foreach (var (session, contract, _) in Sessions)
        {
            if (!session.IsSealed)
                violations.Add($"{session.Name} is not sealed");

            if (!contract.IsAssignableFrom(session))
                violations.Add($"{session.Name} does not implement {contract.Name}");

            var contractMembers = contract.GetMembers().Concat(contract.GetInterfaces().SelectMany(static i => i.GetMembers())).ToArray();
            foreach (var member in session.GetMembers(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            {
                if (member.MemberType is not (MemberTypes.Method or MemberTypes.Property) ||
                    member is MethodInfo { IsSpecialName: true })
                    continue;

                bool represented = member switch
                {
                    PropertyInfo property => contractMembers.OfType<PropertyInfo>().Any(p =>
                        p.Name == property.Name && p.PropertyType == property.PropertyType),
                    MethodInfo method => contractMembers.OfType<MethodInfo>().Any(m => SameSignature(m, method)),
                    _ => true
                };

                if (!represented)
                    violations.Add($"{session.Name}.{member.Name} is missing from {contract.Name}");
            }
        }

        Assert.Empty(violations);
    }

    [Fact]
    public void AppletSessions_PublishFeatureGatesInNestedFeaturesClass()
    {
        var violations = new List<string>();

        foreach (var (session, _, _) in Sessions)
        {
            var features = session.GetNestedType("Features", BindingFlags.Public);
            if (features is null || !features.IsAbstract || !features.IsSealed)
            {
                violations.Add($"{session.Name} has no public static nested Features class");
                continue;
            }

            var gates = features.GetProperties(BindingFlags.Public | BindingFlags.Static)
                .Where(static property => property.PropertyType == typeof(Feature))
                .ToArray();
            if (gates.Length == 0)
                violations.Add($"{session.Name}.Features declares no Feature properties");

            foreach (var gate in gates)
            {
                if (gate.CanWrite)
                    violations.Add($"{session.Name}.Features.{gate.Name} is settable");
                if (gate.Name.StartsWith("Feature", StringComparison.Ordinal))
                    violations.Add($"{session.Name}.Features.{gate.Name} repeats the Feature prefix");
            }

            if (features.GetFields(BindingFlags.Public | BindingFlags.Static).Any(static f => f.FieldType == typeof(Feature)))
                violations.Add($"{session.Name}.Features exposes Feature fields instead of properties");

            var sessionGates = session.GetMembers(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
                .Where(static member => member switch
                {
                    FieldInfo field => field.FieldType == typeof(Feature),
                    PropertyInfo property => property.PropertyType == typeof(Feature),
                    _ => false
                });
            foreach (var member in sessionGates)
                violations.Add($"{session.Name}.{member.Name} is a gate outside {session.Name}.Features");
        }

        var sessionTypes = Sessions.Select(static s => s.Session).ToHashSet();
        foreach (var assembly in sessionTypes.Select(static s => s.Assembly).Distinct())
        {
            var standalone = assembly.GetExportedTypes()
                .Where(type => !type.IsNested && !sessionTypes.Contains(type) && DeclaresStaticFeatures(type));
            foreach (var type in standalone)
                violations.Add($"{type.FullName} declares gates outside a session's Features class");
        }

        Assert.Empty(violations);
    }

    private static bool DeclaresStaticFeatures(Type type) =>
        type.GetFields(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Any(static field => field.FieldType == typeof(Feature)) ||
        type.GetProperties(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Any(static property => property.PropertyType == typeof(Feature));

    internal static bool SameSignature(MethodInfo left, MethodInfo right) =>
        left.Name == right.Name &&
        left.GetGenericArguments().Length == right.GetGenericArguments().Length &&
        SameTypeShape(left.ReturnType, right.ReturnType) &&
        left.GetParameters().Zip(right.GetParameters()).All(static parameters =>
            SameTypeShape(parameters.First.ParameterType, parameters.Second.ParameterType) &&
            parameters.First.Name == parameters.Second.Name &&
            parameters.First.IsOptional == parameters.Second.IsOptional &&
            Equals(parameters.First.RawDefaultValue, parameters.Second.RawDefaultValue)) &&
        left.GetParameters().Length == right.GetParameters().Length;

    private static bool SameTypeShape(Type left, Type right)
    {
        if (left.IsGenericParameter || right.IsGenericParameter)
            return left.IsGenericParameter && right.IsGenericParameter &&
                left.GenericParameterPosition == right.GenericParameterPosition;

        if (left.IsGenericType || right.IsGenericType)
            return left.IsGenericType && right.IsGenericType &&
                left.GetGenericTypeDefinition() == right.GetGenericTypeDefinition() &&
                left.GetGenericArguments().Zip(right.GetGenericArguments()).All(static types =>
                    SameTypeShape(types.First, types.Second));

        return left == right;
    }

    internal static IEnumerable<MethodInfo> GetDeviceExtensionMethods(Type session) =>
        session.Assembly.GetTypes()
            .SelectMany(static type => type.GetMethods(BindingFlags.Public | BindingFlags.Static))
            .Where(static method => method.GetParameters() is [{ ParameterType: var firstType }, ..] &&
                firstType == typeof(IYubiKey));
}