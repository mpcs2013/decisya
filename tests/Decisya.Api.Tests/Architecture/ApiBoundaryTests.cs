using System.Reflection;
using NetArchTest.Rules;

namespace Decisya.Api.Tests.Architecture;

/// <summary>
/// Hosts get telemetry only through <c>AddServiceDefaults</c>; only
/// <c>Decisya.ServiceDefaults</c> ever references OpenTelemetry directly (#22 adds
/// <c>Decisya.Modules.*</c> to this rule).
/// </summary>
public class ApiBoundaryTests
{
    // G2 (issue #17): Decisya reaches Keycloak only through standard OIDC and JWT, never a
    // vendor client SDK, so the IdP stays replaceable (ADR-0002's option analysis).
    private static readonly string[] KeycloakSdkNamespaces = ["Keycloak", "Keycloak.AuthServices", "FS.Keycloak"];

    private static readonly string[] TestcontainersNamespaces = ["DotNet.Testcontainers", "Testcontainers"];

    private static readonly string[] BoundaryCheckedAssemblyNames =
        ["Decisya.Api", "Decisya.ServiceDefaults", "Decisya.SharedKernel"];

    [Fact]
    public void Decisya_Api_does_not_depend_on_OpenTelemetry_directly()
    {
        var result = Types.InAssembly(typeof(Program).Assembly)
            .ShouldNot()
            .HaveDependencyOn("OpenTelemetry")
            .GetResult();

        result.IsSuccessful.Should().BeTrue(string.Join(", ", result.FailingTypeNames ?? []));
    }

    [Theory]
    [MemberData(nameof(BoundaryCheckedAssemblies))]
    public void No_type_depends_on_a_Keycloak_client_SDK_namespace(string assemblyName)
    {
        var assembly = ResolveAssembly(assemblyName);

        foreach (var keycloakSdkNamespace in KeycloakSdkNamespaces)
        {
            var result = Types.InAssembly(assembly).ShouldNot().HaveDependencyOn(keycloakSdkNamespace).GetResult();

            result.IsSuccessful.Should().BeTrue(
                $"{assemblyName} must reach Keycloak only through standard OIDC/JWT, never '{keycloakSdkNamespace}': " +
                string.Join(", ", result.FailingTypeNames ?? []));
        }
    }

    // G2 (issue #18, 0.06 BFF): the BFF is a separate host that talks to Decisya.Api over
    // HTTP; none of the API-side assemblies may reach back into it.
    [Theory]
    [MemberData(nameof(BoundaryCheckedAssemblies))]
    public void No_type_depends_on_Decisya_Bff(string assemblyName)
    {
        var assembly = ResolveAssembly(assemblyName);

        var result = Types.InAssembly(assembly).ShouldNot().HaveDependencyOn("Decisya.Bff").GetResult();

        result.IsSuccessful.Should().BeTrue(
            $"{assemblyName} must not depend on Decisya.Bff (the BFF talks to the API over HTTP, never in-process): " +
            string.Join(", ", result.FailingTypeNames ?? []));
    }

    [Theory]
    [MemberData(nameof(BoundaryCheckedAssemblies))]
    public void No_type_depends_on_Testcontainers(string assemblyName)
    {
        var assembly = ResolveAssembly(assemblyName);

        foreach (var testcontainersNamespace in TestcontainersNamespaces)
        {
            var result = Types.InAssembly(assembly).ShouldNot().HaveDependencyOn(testcontainersNamespace).GetResult();

            result.IsSuccessful.Should().BeTrue(
                $"{assemblyName} must not reference Testcontainers (test-only): " +
                string.Join(", ", result.FailingTypeNames ?? []));
        }
    }

    // #164 G2 (replaces #20's "only Decisya.Api.Authentication may"): the mechanism lives in
    // Ostium.Authentication.Jwt, so nothing in Decisya.Api, with no namespace exception, may depend on
    // JwtBearer or Microsoft.IdentityModel types.
    [Fact]
    public void Decisya_Api_does_not_depend_on_JwtBearer_or_IdentityModel()
    {
        foreach (var dependency in new[] { "Microsoft.AspNetCore.Authentication.JwtBearer", "Microsoft.IdentityModel" })
        {
            var result = Types.InAssembly(typeof(Program).Assembly)
                .ShouldNot().HaveDependencyOn(dependency)
                .GetResult();

            result.IsSuccessful.Should().BeTrue(
                $"Decisya.Api must not depend on '{dependency}': " + string.Join(", ", result.FailingTypeNames ?? []));
        }
    }

    // #164 G2: Ostium types are confined to Decisya.Api.Authentication and Program.
    [Fact]
    public void Only_Decisya_Api_Authentication_and_Program_depend_on_Ostium()
    {
        var result = Types.InAssembly(typeof(Program).Assembly)
            .That().DoNotResideInNamespace("Decisya.Api.Authentication")
            .And().DoNotHaveNameStartingWith("Program")
            .ShouldNot().HaveDependencyOn("Ostium")
            .GetResult();

        result.IsSuccessful.Should().BeTrue(
            "only Decisya.Api.Authentication and Program may depend on 'Ostium': " + string.Join(", ", result.FailingTypeNames ?? []));
    }

    // #164 G2 (Story 4, B6): caller context stays in CallerContextMiddleware; Decisya does not use
    // Ostium's seam. Reflection by name, so the rule is not a compile-time reference; the first
    // assertion keeps it from passing vacuously if the interface were renamed or moved.
    [Fact]
    public void No_Decisya_Api_type_implements_ICallerContextHook()
    {
        const string HookFullName = "Ostium.Authentication.Jwt.ICallerContextHook";

        var ostiumAssembly = Assembly.Load("Ostium.Authentication.Jwt");
        ostiumAssembly.GetType(HookFullName).Should().NotBeNull("the rule needs the real interface name");

        var implementers = typeof(Program).Assembly.GetTypes()
            .Where(type => type.GetInterfaces().Any(i => string.Equals(i.FullName, HookFullName, StringComparison.Ordinal)))
            .Select(type => type.FullName)
            .ToList();

        implementers.Should().BeEmpty("Decisya keeps its caller context in CallerContextMiddleware, not in Ostium's hook");
    }

    // #20 G2 D4: forwarded headers stay off until 0.16; no type may even reference the
    // middleware that would trust them.
    [Fact]
    public void No_type_depends_on_ForwardedHeaders()
    {
        foreach (var dependency in new[] { "Microsoft.AspNetCore.HttpOverrides", "Microsoft.AspNetCore.Builder.ForwardedHeadersExtensions" })
        {
            var result = Types.InAssembly(typeof(Program).Assembly).ShouldNot().HaveDependencyOn(dependency).GetResult();

            result.IsSuccessful.Should().BeTrue(
                $"Decisya.Api must not depend on '{dependency}' (D4): " + string.Join(", ", result.FailingTypeNames ?? []));
        }
    }

    // #20 G2: the handler uses JsonWebTokenHandler; System.IdentityModel.Tokens.Jwt (the older
    // JwtSecurityTokenHandler family) must never be reachable.
    [Fact]
    public void No_type_depends_on_the_legacy_JwtSecurityTokenHandler_namespace()
    {
        var result = Types.InAssembly(typeof(Program).Assembly)
            .ShouldNot().HaveDependencyOn("System.IdentityModel.Tokens.Jwt")
            .GetResult();

        result.IsSuccessful.Should().BeTrue(string.Join(", ", result.FailingTypeNames ?? []));
    }

    // #20 G2 static rule, updated by #21, #23, #24, #25, #341 and #401 (R-L14; G2's "Static rule, update" rows):
    // Decisya.Api.csproj carries exactly seven ProjectReferences (Decisya.ServiceDefaults,
    // Decisya.Modules.Tenancy, Decisya.Modules.Entitlements, Decisya.Modules.Audit,
    // Decisya.Modules.Admin, Decisya.Modules.Ledger, Decisya.Modules.IdentityOps) and exactly three PackageReferences (since #164 the
    // Ostium JWT package, which brings JwtBearer transitively; since #231 WolverineFx, the one approved
    // messaging package, in-process only per ADR-0024 point 2, so no Wolverine store or transport package;
    // since #341 Microsoft.AspNetCore.OpenApi, in Decisya.Api only, G3 M341-06): EF Core reaches Decisya.Api
    // only transitively, through the modules, never as a direct package reference.
    [Fact]
    public void Decisya_Api_csproj_has_exactly_the_ServiceDefaults_Tenancy_Entitlements_Audit_Admin_Ledger_and_IdentityOps_ProjectReferences_and_only_the_Ostium_Jwt_WolverineFx_and_OpenApi_packages()
    {
        var csprojPath = RepoPaths.Find(Path.Combine("src", "Decisya.Api", "Decisya.Api.csproj"));
        var content = File.ReadAllText(csprojPath);

        var projectReferenceCount = System.Text.RegularExpressions.Regex.Count(content, "<ProjectReference\\b");
        projectReferenceCount.Should().Be(7, "Decisya.Api should reference only Decisya.ServiceDefaults, Decisya.Modules.Tenancy, Decisya.Modules.Entitlements, Decisya.Modules.Audit, Decisya.Modules.Admin, Decisya.Modules.Ledger and Decisya.Modules.IdentityOps");
        content.Should().Contain("Decisya.ServiceDefaults.csproj");
        content.Should().Contain("Decisya.Modules.Tenancy.csproj");
        content.Should().Contain("Decisya.Modules.Entitlements.csproj");
        content.Should().Contain("Decisya.Modules.Audit.csproj");
        content.Should().Contain("Decisya.Modules.Admin.csproj");
        content.Should().Contain("Decisya.Modules.Ledger.csproj");
        content.Should().Contain("Decisya.Modules.IdentityOps.csproj");

        var packageReferenceIds = System.Text.RegularExpressions.Regex
            .Matches(content, "<PackageReference Include=\"([^\"]+)\"")
            .Select(match => match.Groups[1].Value)
            .ToList();

        packageReferenceIds.Should().BeEquivalentTo(["Ostium.Authentication.Jwt", "WolverineFx", "Microsoft.AspNetCore.OpenApi"]);
    }

    // #341 R-L15 (G3 M341-06 (c)): no src assembly maps an OpenAPI route, so production serves no document.
    // The generated "ledger" document is read in-process only. Only Decisya.Api references the package, so
    // the Api assembly is the one that could call MapOpenApi; the walk covers every type and method body.
    [Fact]
    public void No_Decisya_Api_type_references_MapOpenApi()
    {
        using var assembly = Mono.Cecil.AssemblyDefinition.ReadAssembly(typeof(Program).Assembly.Location);

        var references = assembly.MainModule.GetTypes()
            .SelectMany(type => type.Methods.Where(method => method.HasBody).Select(method => (type, method)))
            .SelectMany(entry => entry.method.Body.Instructions
                .Select(instruction => instruction.Operand as Mono.Cecil.MethodReference)
                .Where(target => target is not null && string.Equals(target.Name, "MapOpenApi", StringComparison.Ordinal))
                .Select(_ => entry.type.FullName))
            .Distinct()
            .ToList();

        references.Should().BeEmpty("no OpenAPI route may be mapped (R-L15, M341-06 (c))");
    }

    // G3 S-2 (issue #23, T-02; ADR-0012 point 4): Decisya.Api sits outside ArchitectureScope, and
    // TenantDbContext subclasses expose a public (options, ICurrentTenant) constructor, so any
    // type here that mints a tenant scope could open a module context for any tenant with no
    // rule noticing. Only CallerContextMiddleware (FromClaim, from the validated token's claim)
    // may reference these members. Same method-reference walk as CrossTenantQueryRule, whose
    // BypassList this set mirrors; #25's admin endpoint must not add a second type here.
    // #231 (ADR-0024 point 3; architecture rule R9): EnvelopeTenantMiddleware is the one second minter.
    [Fact]
    public void Only_CallerContextMiddleware_and_EnvelopeTenantMiddleware_mint_a_tenant_resolution_in_Decisya_Api()
    {
        var mintingMembers = new HashSet<string>(StringComparer.Ordinal) { "For", "FromClaim", "get_NoTenant" };
        var methodReferencingOpCodes = new HashSet<Mono.Cecil.Cil.OpCode>
        {
            Mono.Cecil.Cil.OpCodes.Call, Mono.Cecil.Cil.OpCodes.Callvirt, Mono.Cecil.Cil.OpCodes.Newobj,
            Mono.Cecil.Cil.OpCodes.Ldftn, Mono.Cecil.Cil.OpCodes.Ldvirtftn, Mono.Cecil.Cil.OpCodes.Ldtoken,
        };

        using var assembly = Mono.Cecil.AssemblyDefinition.ReadAssembly(typeof(Program).Assembly.Location);

        var references = assembly.MainModule.GetTypes()
            .SelectMany(type => type.Methods.Where(method => method.HasBody).Select(method => (type, method)))
            .SelectMany(entry => entry.method.Body.Instructions
                .Where(instruction => methodReferencingOpCodes.Contains(instruction.OpCode))
                .Select(instruction => instruction.Operand is Mono.Cecil.MethodReference reference
                    ? reference is Mono.Cecil.GenericInstanceMethod generic ? generic.ElementMethod : reference
                    : null)
                .Where(target => target is not null
                    && target.DeclaringType.FullName == "Decisya.SharedKernel.Tenancy.TenantResolution"
                    && mintingMembers.Contains(target.Name))
                .Select(target => (Type: OutermostType(entry.type).FullName, Member: target!.Name)))
            .Distinct()
            .ToList();

        var minters = references.Select(reference => reference.Type).Distinct().Order().ToList();

        // A third minter must come with its own G2 and G3 review.
        minters.Should().Equal(
            ["Decisya.Api.Authentication.CallerContextMiddleware", "Decisya.Api.Messaging.EnvelopeTenantMiddleware"]);

        // The envelope middleware mints only from the exact canonical tenant text it validated first.
        references.Where(reference => reference.Type == "Decisya.Api.Messaging.EnvelopeTenantMiddleware")
            .Select(reference => reference.Member)
            .Should().BeEquivalentTo(["For"], "the envelope middleware never calls FromClaim or NoTenant");
    }

    // #26 G2 D1: the capability manifest uses only Entitlements.Contracts (the public service and
    // FeatureKeys) and SharedKernel: no EF Core, no Npgsql, no module internals, no admin contracts.
    [Fact]
    public void Capabilities_types_depend_only_on_Entitlements_Contracts_and_SharedKernel_among_Decisya_assemblies()
    {
        var types = Types.InAssembly(typeof(Program).Assembly).That().ResideInNamespace("Decisya.Api.Capabilities");
        types.GetTypes().Should().NotBeEmpty("Decisya.Api.Capabilities must exist (issue #26)");

        foreach (var banned in new[]
        {
            "Microsoft.EntityFrameworkCore", "Npgsql", "Decisya.Modules.Entitlements.Contracts.Admin",
            "Decisya.Modules.Tenancy", "Decisya.Modules.Admin", "Decisya.Modules.Audit",
        })
        {
            var result = types.ShouldNot().HaveDependencyOn(banned).GetResult();
            result.IsSuccessful.Should().BeTrue($"Decisya.Api.Capabilities must not depend on '{banned}': " + string.Join(", ", result.FailingTypeNames ?? []));
        }

        var capabilityTypes = Types.InAssembly(typeof(Program).Assembly).That().ResideInNamespace("Decisya.Api.Capabilities");
        var decisyaDependencies = capabilityTypes.Should()
            .OnlyHaveDependenciesOn("System", "Microsoft", "NodaTime", "Decisya.Api.Capabilities", "Decisya.Modules.Entitlements.Contracts", "Decisya.SharedKernel")
            .GetResult();
        decisyaDependencies.IsSuccessful.Should().BeTrue(string.Join(", ", decisyaDependencies.FailingTypeNames ?? []));
    }

    private static Mono.Cecil.TypeDefinition OutermostType(Mono.Cecil.TypeDefinition type)
    {
        while (type.DeclaringType is not null)
        {
            type = type.DeclaringType;
        }

        return type;
    }

    // #20 G2 static rule (T-11): neither IdentityModel PII/security-artifact logging flag ever
    // appears anywhere under src/, so an exception message never carries a claim or a token.
    [Fact]
    public void No_file_under_src_enables_IdentityModel_PII_or_security_artifact_logging()
    {
        var srcRoot = RepoPaths.Find("src");
        var offendingFiles = ScanExclusions.EnumerateFiles(RepoPaths.Find(string.Empty), srcRoot, "*.cs")
            .Where(path => File.ReadAllText(path).Contains("ShowPII", StringComparison.Ordinal)
                || File.ReadAllText(path).Contains("LogCompleteSecurityArtifact", StringComparison.Ordinal))
            .ToList();

        offendingFiles.Should().BeEmpty(string.Join(", ", offendingFiles));
    }

    // #25 G2 (R-7), G3 G4-25-04: nothing under src/ may log or buffer a request body, and no
    // connection string or setting may ask Npgsql for the server's row detail (which would carry the
    // override reason in a check-constraint message).
    [Theory]
    [InlineData("AddHttpLogging")]
    [InlineData("UseHttpLogging")]
    [InlineData("AddW3CLogging")]
    [InlineData("UseW3CLogging")]
    [InlineData("EnableBuffering")]
    public void No_file_under_src_logs_or_buffers_a_request_body(string banned) =>
        FilesUnderSrcContaining(banned, "*.cs").Should().BeEmpty($"'{banned}' must never appear under src/ (G4-25-04)");

    // #401 (G3 S401-01, orchestrator's recorded call at G4): the one narrow exception. Exactly this file may
    // assign the switch, and only the value false (IdentityOpsConnection forces the redaction on by code).
    // Any other value in this file, and the switch in any other file, still fails.
    private const string IdentityOpsConnectionRelativePath =
        "src/Modules/IdentityOps/Decisya.Modules.IdentityOps/Infrastructure/IdentityOpsConnection.cs";

    // #413 (G3 M413-04 (d), G2 "G4 clarification 2026-12-12"): the second exempt file, LedgerDbContextOptions.cs,
    // forces the switch off the same way. The exemption is an exact set of two paths (ordinal match).
    private const string LedgerDbContextOptionsRelativePath =
        "src/Modules/Ledger/Decisya.Modules.Ledger/Infrastructure/LedgerDbContextOptions.cs";

    private static readonly HashSet<string> ErrorDetailExemptPaths = new(StringComparer.Ordinal)
    {
        IdentityOpsConnectionRelativePath,
        LedgerDbContextOptionsRelativePath,
    };

    private const string AllowedErrorDetailAssignment = @"\bIncludeErrorDetail\s*=(?!=)\s*false\s*[,;]";

    [Theory]
    [InlineData("Include Error Detail")]
    [InlineData("IncludeErrorDetail(?!s)")] // not JwtBearer's unrelated IncludeErrorDetails (false since #20)
    public void No_file_under_src_enables_Npgsql_error_detail(string banned)
    {
        foreach (var pattern in new[] { "*.cs", "*.json", "*.csproj", "*.props", "*.targets" })
        {
            FilesUnderSrcContaining(banned, pattern, asRegex: true)
                .Where(path => !IsOnlyTheAllowedErrorDetailAssignment(path, banned))
                .Should().BeEmpty($"'{banned}' must never appear under src/ ({pattern}; G4-25-04)");
        }
    }

    private static bool IsOnlyTheAllowedErrorDetailAssignment(string path, string banned)
    {
        var relative = Path.GetRelativePath(RepoPaths.Find(string.Empty), path).Replace('\\', '/');
        return IsOnlyTheAllowedErrorDetailAssignment(relative, File.ReadAllText(path), banned);
    }

    private static bool IsOnlyTheAllowedErrorDetailAssignment(string relative, string content, string banned)
    {
        if (!ErrorDetailExemptPaths.Contains(relative))
        {
            return false;
        }

        var withoutAllowed = System.Text.RegularExpressions.Regex.Replace(
            content, AllowedErrorDetailAssignment, string.Empty, System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        return !System.Text.RegularExpressions.Regex.IsMatch(
            withoutAllowed, banned, System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    }

    // #401 red fixtures (G3 S401-01): the exception is one file and one value. A file the scan finds that is not
    // "only the allowed assignment" is reported by the test above.
    [Theory]
    [InlineData("Include Error Detail")]
    [InlineData("IncludeErrorDetail(?!s)")]
    public void The_Npgsql_error_detail_exception_covers_the_assignment_of_false_in_one_file_only(string banned)
    {
        const string False = "var b = new NpgsqlConnectionStringBuilder(s) { IncludeErrorDetail = false, };";
        const string True = "var b = new NpgsqlConnectionStringBuilder(s) { IncludeErrorDetail = true, };";
        const string Keyword = "var s = \"Host=h;Include Error Detail=true\";";
        const string Other = "src/Modules/Ledger/Decisya.Modules.Ledger/Infrastructure/LedgerConnection.cs";

        if (banned.StartsWith("IncludeErrorDetail", StringComparison.Ordinal))
        {
            IsOnlyTheAllowedErrorDetailAssignment(IdentityOpsConnectionRelativePath, False, banned).Should().BeTrue();
            IsOnlyTheAllowedErrorDetailAssignment(IdentityOpsConnectionRelativePath, True, banned).Should().BeFalse("true is never exempt, even in that file");
            IsOnlyTheAllowedErrorDetailAssignment(Other, False, banned).Should().BeFalse("false is exempt in that file only");
            IsOnlyTheAllowedErrorDetailAssignment(Other, True, banned).Should().BeFalse();

            // #413: the second exempt file takes false and nothing else; false in another Ledger file is still refused.
            const string OtherLedger = "src/Modules/Ledger/Decisya.Modules.Ledger/Infrastructure/LedgerDbContext.cs";
            IsOnlyTheAllowedErrorDetailAssignment(LedgerDbContextOptionsRelativePath, False, banned).Should().BeTrue();
            IsOnlyTheAllowedErrorDetailAssignment(LedgerDbContextOptionsRelativePath, True, banned).Should().BeFalse("true is never exempt, even in that file");
            IsOnlyTheAllowedErrorDetailAssignment(OtherLedger, False, banned).Should().BeFalse("false is exempt in the two named files only");
            IsOnlyTheAllowedErrorDetailAssignment(OtherLedger, True, banned).Should().BeFalse();
        }
        else
        {
            IsOnlyTheAllowedErrorDetailAssignment(IdentityOpsConnectionRelativePath, Keyword, banned).Should().BeFalse("the connection-string keyword is never exempt");
            IsOnlyTheAllowedErrorDetailAssignment(LedgerDbContextOptionsRelativePath, Keyword, banned).Should().BeFalse("the connection-string keyword is never exempt");
            IsOnlyTheAllowedErrorDetailAssignment(Other, Keyword, banned).Should().BeFalse();
        }
    }

    // #25 G3 G4-25-05 (T-12): a GET must never become a DELETE or PUT at the API.
    [Fact]
    public void No_file_under_src_uses_UseHttpMethodOverride()
    {
        foreach (var pattern in new[] { "*.cs", "*.csproj" })
        {
            FilesUnderSrcContaining("UseHttpMethodOverride", pattern).Should().BeEmpty("method override is banned (G4-25-05)");
        }
    }

    private static List<string> FilesUnderSrcContaining(string needle, string filePattern, bool asRegex = false)
    {
        var srcRoot = RepoPaths.Find("src");
        var separator = Path.DirectorySeparatorChar;
        return ScanExclusions.EnumerateFiles(RepoPaths.Find(string.Empty), srcRoot, filePattern)
            .Where(path => !path.Contains($"{separator}obj{separator}", StringComparison.Ordinal)
                && !path.Contains($"{separator}bin{separator}", StringComparison.Ordinal))
            .Where(path => asRegex
                ? System.Text.RegularExpressions.Regex.IsMatch(File.ReadAllText(path), needle, System.Text.RegularExpressions.RegexOptions.IgnoreCase)
                : File.ReadAllText(path).Contains(needle, StringComparison.Ordinal))
            .ToList();
    }

    public static IEnumerable<object[]> BoundaryCheckedAssemblies() =>
        BoundaryCheckedAssemblyNames.Select(name => new object[] { name });

    private static Assembly ResolveAssembly(string assemblyName) =>
        string.Equals(assemblyName, typeof(Program).Assembly.GetName().Name, StringComparison.Ordinal)
            ? typeof(Program).Assembly
            : Assembly.Load(assemblyName);
}
