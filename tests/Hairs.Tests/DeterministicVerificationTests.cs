// SPDX-FileCopyrightText: 2026 HAIRS contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using System.Text.Json.Nodes;
using Hairs.Cli.Assurance;

namespace Hairs.Tests;

public sealed class DeterministicVerificationTests
{
    [Theory(Timeout = 600000)]
    [InlineData("passed", 1, false, false, true)]
    [InlineData("failed", 1, false, false, false)]
    [InlineData("ambiguous", 1, false, false, false)]
    [InlineData(null, 4, false, false, false)]
    [InlineData(null, 1, true, false, false)]
    [InlineData("incomplete", 1, false, true, false)]
    [InlineData("passed", 2, false, false, false)]
    public void Release_checks_use_only_current_unambiguous_scoped_evidence(
        string? expectedResult, int tier, bool changeReference, bool directive, bool credit)
    {
        using var project = new TemporaryComponent();
        bool native = tier == 2;
        project.Project("Probe.csproj");
        project.Write("hairs.config.json", """
            {
              "schema": 1,
              "projects": ["Probe.csproj"],
              "verificationPolicy": "verification.json",
              "spdx": {"copyright": ["2026 HAIRS contributors"], "license": "Apache-2.0"}
            }
            """);
        const string constant = "public const int Limit = 42;";
        const string pinvoke = """
            [global::System.Runtime.InteropServices.DllImportAttribute("kernel32.dll", SetLastError = true)]
            [return: global::System.Runtime.InteropServices.MarshalAs(global::System.Runtime.InteropServices.UnmanagedType.Bool)]
            internal static extern bool CloseHandle(nint handle);
            """;
        string source = """
            namespace Probe;

            // Hairs-AI: Origin=AI; IP=None; Security=Low; Resources=0; Fingerprint=TBF
            // Hairs-Human: PENDING
            public static class Constants
            {
                // Hairs-AI: Origin=AI; IP=None; Security=Low; Resources=0; Fingerprint=TBF
                // Hairs-Human: PENDING
                public const int Limit = 42;
            }
            """;
        project.Write("Constants.cs", (directive ? "#define DECLARATIONS\n" : "") +
            (native ? source.Replace(constant, pinvoke.Replace("\n", "\n    ")) : source));
        Assert.Equal(0, project.Run("generate", "--root", project.Root).Exit);

        var entry = new
        {
            file = "Constants.cs",
            assembly = "Probe",
            subject = native ? "Probe.Constants.CloseHandle(nint)" : "Probe.Constants.Limit",
            scope = native ? "native-api-declaration-syntax" : "literal-constant-declaration",
            locator = "test specification, §1",
            declaration = native ? pinvoke : expectedResult == "failed" ? "public const int Limit = 43;" : constant,
        };
        string catalog = JsonSerializer.Serialize(new
        {
            schema = 1,
            reference = "Test specification",
            version = "1",
            tier,
            entries = expectedResult == "ambiguous" ? new[] { entry, entry } : new[] { entry },
        });
        project.Write("reference.json", catalog);
        var policy = new JsonObject
        {
            ["schema"] = 1,
            ["reviewer"] = "Test Reviewer",
            ["rulesetVersion"] = DeterministicVerification.RulesetVersion,
            ["referenceFile"] = "reference.json",
        };
        project.Write("verification.json", policy.ToJsonString());

        JsonObject Check()
        {
            var result = project.Run("check", "--root", project.Root, "--release", "--json", "-");
            Assert.Equal(1, result.Exit);
            return JsonNode.Parse(result.Output)!.AsObject();
        }

        JsonNode proposed = Check()["deterministicVerification"]!;
        policy["referenceFingerprint"] = proposed["referenceFingerprint"]!.GetValue<string>();
        policy["verifierFingerprint"] = proposed["verifierFingerprint"]!.GetValue<string>();
        project.Write("verification.json", policy.ToJsonString());
        if (changeReference)
            project.Write("reference.json", catalog + "\n");

        JsonObject check = Check();
        Assert.Equal(credit ? 1 : 2, check["rules"]!["J11"]!.GetValue<int>());
        Assert.Equal(expectedResult is "failed" or null ? ["J11", "J12"] : ["J11"], check["rules"]!.AsObject().Select(rule => rule.Key));
        JsonNode verification = check["deterministicVerification"]!;
        if (expectedResult is null)
        {
            Assert.NotNull(verification["problem"]);
            Assert.Empty(verification["results"]!.AsArray());
            return;
        }

        JsonArray results = verification["results"]!.AsArray();
        Assert.Equal(expectedResult == "ambiguous" ? 2 : 1, results.Count);
        Assert.All(results, evidence =>
        {
            Assert.Equal(expectedResult, evidence!["result"]!.GetValue<string>());
            Assert.Equal(!credit, evidence["humanReviewRequired"]!.GetValue<bool>());
            Assert.StartsWith("sha256:", evidence["sourceFingerprint"]!.GetValue<string>());
        });
        Assert.Contains("PENDING", project.Read("Constants.cs"));
    }

    [Theory(Timeout = 600000)]
    [InlineData("public const int Limit = 0x2A;", "public const int Limit = 42;", "passed")]
    [InlineData("public const int Limit = 4_2;", "public const int Limit = 42;", "passed")]
    [InlineData("public const int Limit = -1;", "public const int Limit = -1;", "passed")]
    [InlineData("public const int Limit = 1 << 3;", "public const int Limit = 8;", "passed")]
    [InlineData("public const int Limit = unchecked((int)0x80070490);", "public const int Limit = -2147023728;", "passed")]
    [InlineData("public const long Limit = 42L;", "public const long Limit = 42;", "passed")]
    [InlineData("public const nuint Limit = 0x400445a0;", "public const nuint Limit = 1074021792;", "passed")]
    [InlineData("public const string Limit = @\"a\\b\";", "public const string Limit = \"a\\\\b\";", "passed")]
    [InlineData("public const uint Limit = uint.MaxValue;", "public const uint Limit = 0xFFFFFFFF;", "passed")]
    [InlineData("public const string Limit = @\"a\r\nb\";", "public const string Limit = \"a\\nb\";", "incomplete")]
    [InlineData("public const string Limit = @\"a\r\nb\";", "public const string Limit = \"a\\r\\nb\";", "incomplete")]
    [InlineData("public const string Limit = @\"a\nb\";", "public const string Limit = \"a\\nb\";", "incomplete")]
    [InlineData("public const string Limit = \"\"\"\r\n    a\r\n    \"\"\";", "public const string Limit = \"a\";", "passed")]
    [InlineData("public const int Limit = @\"\n\" == \"\\n\" ? 42 : 43;", "public const int Limit = 42;", "incomplete")]
    [InlineData("public const int Limit = @\"\r\n\" == \"\\n\" ? 43 : 42;", "public const int Limit = 42;", "incomplete")]
    [InlineData("public const bool Limit = @\"\n\" == \"\\n\";", "public const bool Limit = true;", "incomplete")]
    [InlineData("public const string Limit = @\"\n\" == \"\\n\" ? \"a\" : \"b\";", "public const string Limit = \"a\";", "incomplete")]
    [InlineData("public const string Limit = \"a\\r\\nb\";", "public const string Limit = \"a\\nb\";", "failed", "value", "\"a\\nb\"", "\"a\\r\\nb\"")]
    [InlineData("const int Limit = 42;", "private const int Limit = 42;", "passed")]
    [InlineData("internal protected const int Limit = 42;", "protected internal const int Limit = 42;", "passed")]
    [InlineData("public const int Limit = 42;", "const int Limit = 42;", "passed")]
    [InlineData("public const int Limit = 43;", "public const int Limit = 42;", "failed", "value", "42", "43")]
    [InlineData("public const long Limit = 42;", "public const int Limit = 42;", "incomplete", "type", "int", "long")]
    [InlineData("public const long Limit = 43;", "public const int Limit = 42;", "failed", "value", "42", "43")]
    [InlineData("public const int Limit = unchecked((int)0xC0000005);", "public const uint Limit = 0xC0000005;", "incomplete", "value", "3221225477", "-1073741819")]
    [InlineData("public const long Limit = -1;", "public const uint Limit = 0xFFFFFFFF;", "failed", "value", "4294967295", "-1")]
    [InlineData("public const decimal Limit = 100m;", "public const int Limit = 256;", "failed", "value", "256", "100")]
    [InlineData("public const double Limit = 10;", "public const int Limit = 16;", "failed", "value", "16", "10")]
    [InlineData("public const float Limit = 1.414213562f;", "public const double Limit = 1.414213562;", "incomplete", "value", "1.414213562", "1.4142135")]
    [InlineData("public const float Limit = 1.415f;", "public const double Limit = 1.414;", "failed", "value", "1.414", "1.415")]
    [InlineData("public const double Limit = 3.14159265358979;", "public const double Limit = 3.14159265358978;", "failed", "value", "3.14159265358978", "3.14159265358979")]
    [InlineData("public const double Limit = 1e23;", "public const decimal Limit = 100000000000000000000000m;", "incomplete", "value", "100000000000000000000000", "1E+23")]
    [InlineData("public const decimal Limit = 1000.0m;", "public const int Limit = 1000;", "incomplete", "value", "1000", "1000.0")]
    [InlineData("public const char Limit = '\\uFEFF';", "public const ushort Limit = 0xFEFF;", "incomplete", "value", "65279", "'\uFEFF'")]
    [InlineData("public const sbyte Limit = -1;", "public const byte Limit = 255;", "incomplete", "value", "255", "-1")]
    [InlineData("public const int Limit = -1;", "public const byte Limit = 255;", "failed", "value", "255", "-1")]
    [InlineData("public const int Limit = 'A';", "public const char Limit = 'A';", "incomplete", "value", "'A'", "65")]
    [InlineData("public const string Limit = \"42\";", "public const int Limit = 42;", "failed", "value", "42", "\"42\"")]
    [InlineData("public const decimal Limit = 1.0m;", "public const decimal Limit = 1.00m;", "incomplete", "value", "1.00", "1.0")]
    [InlineData("internal const int Limit = 42;", "public const int Limit = 42;", "incomplete", "accessibility", "public", "internal")]
    [InlineData("public const int Limit = 42;", "public const int Other = 42;", "failed", "name", "Other", "Limit")]
    [InlineData("public const double Limit = 0.0;", "public const double Limit = -0.0;", "failed", "value", "-0", "0")]
    [InlineData("public const int Limit = Base + 1; private const int Base = 41;", "public const int Limit = 42;", "incomplete")]
    [InlineData("[System.Obsolete] public const int Limit = 42;", "public const int Limit = 42;", "incomplete")]
    public void Constants_are_compared_by_value_and_not_by_spelling(string declaration, string reference, string result,
        string? property = null, string? expected = null, string? actual = null)
    {
        using var project = new TemporaryComponent();
        JsonNode evidence = Single(Verify(project, Constants(declaration), Constant(reference)));

        Assert.Equal(result, evidence["result"]!.GetValue<string>());
        Assert.Equal(result != "passed" || declaration.Contains("nuint"), evidence["humanReviewRequired"]!.GetValue<bool>());
        if (property is not null)
        {
            JsonNode difference = Assert.Single(evidence["properties"]!.AsArray(), item => item!["name"]!.GetValue<string>() == property)!;
            Assert.Equal((result, expected, actual), (difference["result"]!.GetValue<string>(),
                difference["expected"]!.GetValue<string>(), difference["actual"]!.GetValue<string>()));
        }
    }

    [Theory(Timeout = 600000)]
    [InlineData("#nullable enable", "passed")]
    [InlineData("#pragma warning disable CS1591", "passed")]
    [InlineData("#region Limits\n#endregion", "passed")]
    [InlineData("#warning Check the limits", "passed")]
    [InlineData("#if DEBUG\n#endif", "incomplete")]
    [InlineData("#define DECLARATIONS", "incomplete")]
    public void Only_conditional_directives_keep_a_constant_from_being_compared(string directive, string result)
    {
        using var project = new TemporaryComponent();
        JsonNode evidence = Single(Verify(project, directive + "\n" + Constants("public const int Limit = 42;"),
            Constant("public const int Limit = 42;")));
        Assert.Equal(result, evidence["result"]!.GetValue<string>());
    }

    [Theory(Timeout = 600000)]
    [InlineData("[DllImport(\"libc\", SetLastError = true)] internal static extern int close(int fd);", "passed")]
    [InlineData("[System.Runtime.InteropServices.DllImportAttribute(\"libc\", SetLastError = true)] internal static extern int close(int fd);", "passed")]
    [InlineData("[global::System.Runtime.InteropServices.DllImport(@\"libc\", ExactSpelling = false, EntryPoint = \"close\", SetLastError = true)] static internal extern int close(int descriptor);", "passed")]
    [InlineData("[DllImport(\"libc\", SetLastError = true, CallingConvention = System.Runtime.InteropServices.CallingConvention.Winapi)] internal static extern unsafe int close(int fd);", "passed")]
    [InlineData("[DllImport(\"libc\")] internal static extern int close(int fd);", "failed", "setLastError", "true", "false")]
    [InlineData("[DllImport(\"libm\", SetLastError = true)] internal static extern int close(int fd);", "failed", "library", "\"libc\"", "\"libm\"")]
    [InlineData("[DllImport(\"libc\", SetLastError = true)] internal static extern int close(long fd);", "failed", "parameter[0]", "int", "long")]
    [InlineData("[DllImport(\"libc\", SetLastError = true)] internal static extern int close(ref int fd);", "failed", "parameter[0]", "int", "ref int")]
    [InlineData("[DllImport(\"libc\", SetLastError = true)] internal static extern int close(int fd, int flags);", "failed", "parameterCount", "1", "2")]
    [InlineData("[DllImport(\"libc\", SetLastError = true, EntryPoint = \"open\")] internal static extern int close(int fd);", "failed", "entryPoint", "\"close\"", "\"open\"")]
    [InlineData("[DllImport(\"libc\", SetLastError = true, PreserveSig = false)] internal static extern int close(int fd);", "failed", "preserveSig", "true", "false")]
    // What HAIRS cannot judge is no contradiction.
    [InlineData("[DllImport(Library, SetLastError = true)] internal static extern int close(int fd);", "incomplete", "library", "\"libc\"", "Library")]
    [InlineData("[DllImport(\"/lib/libc.so.6\", SetLastError = true)] internal static extern int close(int fd);", "incomplete", "library", "\"libc\"", "\"/lib/libc.so.6\"")]
    [InlineData("[DllImport(\"libc\", SetLastError = true, CallingConvention = CallingConvention.Cdecl)] internal static extern int close(int fd);", "incomplete", "callingConvention", "CallingConvention.Winapi", "CallingConvention.Cdecl")]
    [InlineData("[DllImport(\"libc\", SetLastError = true, ExactSpelling = true)] internal static extern int close(int fd);", "incomplete", "exactSpelling", "false", "true")]
    [InlineData("[DllImport(\"libc\", SetLastError = true)] internal static extern int close(uint fd);", "incomplete", "parameter[0]", "int", "uint")]
    [InlineData("[DllImport(\"libc\", SetLastError = true)] internal static extern int close(Descriptor fd);", "incomplete", "parameter[0]", "int", "Descriptor")]
    [InlineData("[DllImport(\"libc\", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] internal static extern int close(int fd);", "incomplete", "return.MarshalAs", null, "UnmanagedType.Bool")]
    [InlineData("[DllImport(\"libc\")] [System.Obsolete(\"b\")] internal static extern int close(int fd);", "incomplete", "attribute.System.Obsolete", "[System.Obsolete(\"a\")]", "[System.Obsolete(\"b\")]", "[DllImport(\"libc\")] [System.Obsolete(\"a\")] static extern int close(int fd);")]
    [InlineData("[DllImport(\"libc\", SetLastError = true)] [System.Runtime.Versioning.SupportedOSPlatform(\"linux\")] internal static extern int close(int fd);", "incomplete", "attribute.System.Runtime.Versioning.SupportedOSPlatform", null, "[System.Runtime.Versioning.SupportedOSPlatform(\"linux\")]")]
    [InlineData("[LibraryImport(\"libc\", SetLastError = true)] internal static partial int close(int fd);", "incomplete")]
    [InlineData("[DllImport(\"libc\", SetLastError = true, CharSet = CharSet.Unicode)] internal static extern int close(int fd);", "incomplete", "charSet", "CharSet.Ansi", "CharSet.Unicode")]
    // CharSet and MarshalAs decide together how text is passed.
    [InlineData("[DllImport(\"libc\", CharSet = CharSet.Unicode)] internal static extern int close(string fd);", "failed", "parameter[0]", "string as ANSI", "string as UTF-16", "[DllImport(\"libc\")] static extern int close(string fd);")]
    [InlineData("[DllImport(\"libc\")] internal static extern int close(string fd);", "failed", "parameter[0]", "char*", "string as ANSI", "[DllImport(\"libc\", CharSet = CharSet.Unicode)] static extern int close(char* fd);")]
    [InlineData("[DllImport(\"libc\")] internal static extern int close(ref char fd);", "failed", "parameter[0]", "char*", "ref char as ANSI", "[DllImport(\"libc\")] static extern int close(char* fd);")]
    [InlineData("[DllImport(\"libc\")] internal static extern int close(System.Text.StringBuilder fd);", "failed", "parameter[0]", "StringBuilder as UTF-16", "StringBuilder as ANSI", "[DllImport(\"libc\")] static extern int close([MarshalAs(UnmanagedType.LPWStr)] StringBuilder fd);")]
    [InlineData("[DllImport(\"libc\")] internal static extern int close([MarshalAs(UnmanagedType.LPWStr)] string fd);", "incomplete", "charSet", "CharSet.Unicode", "CharSet.Ansi", "[DllImport(\"libc\", CharSet = CharSet.Unicode)] static extern int close(string fd);")]
    [InlineData("[DllImport(\"libc\", CharSet = CharSet.Unicode)] internal static extern int close(string fd);", "incomplete", "charSet", "CharSet.Ansi", "CharSet.Unicode", "[DllImport(\"libc\")] static extern int close([MarshalAs(UnmanagedType.LPWStr)] string fd);")]
    [InlineData("[DllImport(\"libc\", CharSet = CharSet.Unicode)] internal static extern int close([MarshalAs(UnmanagedType.LPWStr)] string fd);", "incomplete", "charSet", "CharSet.Ansi", "CharSet.Unicode", "[DllImport(\"libc\")] static extern int close([MarshalAs(UnmanagedType.LPWStr)] string fd);")]
    [InlineData("[DllImport(\"libc\")] internal static extern int close([MarshalAs(UnmanagedType.LPUTF8Str)] string fd);", "incomplete", "parameter[0]", "string as ANSI", "string as UTF-8", "[DllImport(\"libc\")] static extern int close([MarshalAs(UnmanagedType.LPStr)] string fd);")]
    [InlineData("[DllImport(\"libc\")] internal static extern int close(string fd);", "incomplete", "parameter[0]", "byte*", "string as ANSI", "[DllImport(\"libc\")] static extern int close(byte* fd);")]
    [InlineData("[DllImport(\"libc\", CharSet = CharSet.Auto)] internal static extern int close(string fd);", "incomplete", "parameter[0]", "string as ANSI", "string", "[DllImport(\"libc\")] static extern int close(string fd);")]
    [InlineData("[DllImport(\"libc\", CharSet = CharSet.None)] internal static extern int close([MarshalAs(UnmanagedType.LPStr)] string? fd);", "passed", "parameter[0]", "string as ANSI", "string as ANSI", "[DllImport(\"libc\")] static extern int close(string fd);")]
    [InlineData("[DllImport(\"libc\")] internal static extern int close(byte[]? fd);", "passed", "parameter[0]", "byte[]", "byte[]", "[DllImport(\"libc\")] static extern int close(byte[] fd);")]
    [InlineData("[DllImport(\"libc\")] internal static extern int close(int? fd);", "incomplete", "parameter[0]", "int", "int?", "[DllImport(\"libc\")] static extern int close(int fd);")]
    // A bool takes four bytes unless MarshalAs says otherwise.
    [InlineData("[DllImport(\"libc\")] [return: MarshalAs(UnmanagedType.I1)] internal static extern bool close(int fd);", "passed", "return", "bool as one byte", "bool as one byte", "[DllImport(\"libc\")] [return: MarshalAs(UnmanagedType.U1)] static extern bool close(int fd);")]
    [InlineData("[DllImport(\"libc\")] internal static extern bool close(int fd);", "passed", "return", "bool as four bytes", "bool as four bytes", "[DllImport(\"libc\")] [return: MarshalAs(UnmanagedType.Bool)] static extern bool close(int fd);")]
    [InlineData("[DllImport(\"libc\")] [return: MarshalAs(UnmanagedType.U1)] internal static extern bool close(int fd);", "failed", "return", "bool as four bytes", "bool as one byte", "[DllImport(\"libc\")] static extern bool close(int fd);")]
    [InlineData("[DllImport(\"libc\")] [return: MarshalAs(UnmanagedType.U1)] internal static extern bool close(int fd);", "failed", "return", "int", "bool as one byte", "[DllImport(\"libc\")] static extern int close(int fd);")]
    [InlineData("[DllImport(\"libc\")] [return: MarshalAs(UnmanagedType.U1)] internal static extern bool close(int fd);", "incomplete", "return", "byte", "bool as one byte", "[DllImport(\"libc\")] static extern byte close(int fd);")]
    // Numbers, and options of MarshalAs that only one side states.
    [InlineData("[DllImport(\"libc\")] internal static extern int close([MarshalAs(UnmanagedType.I4)] int fd);", "passed", "parameter[0]", "int", "int", "[DllImport(\"libc\")] static extern int close(int fd);")]
    [InlineData("[DllImport(\"libc\")] internal static extern int close([MarshalAs(UnmanagedType.I4)] int fd);", "incomplete", "parameter[0]", "uint", "int", "[DllImport(\"libc\")] static extern int close([MarshalAs(UnmanagedType.U4)] uint fd);")]
    [InlineData("[DllImport(\"libc\")] internal static extern int close(long fd);", "incomplete", "parameter[0]", "nint", "long", "[DllImport(\"libc\")] static extern int close(nint fd);")]
    [InlineData("[DllImport(\"libc\")] internal static extern int close(int fd);", "failed", "parameter[0]", "nint", "int", "[DllImport(\"libc\")] static extern int close(nint fd);")]
    [InlineData("[DllImport(\"libc\")] internal static extern int close([MarshalAs(UnmanagedType.LPArray)] byte[] fd);", "incomplete", "parameter[0].MarshalAs.SizeParamIndex", "1", null, "[DllImport(\"libc\")] static extern int close([MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 1)] byte[] fd);")]
    [InlineData("[DllImport(\"libc\")] internal static extern int close([MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 2)] byte[] fd);", "failed", "parameter[0].MarshalAs.SizeParamIndex", "1", "2", "[DllImport(\"libc\")] static extern int close([MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 1)] byte[] fd);")]
    [InlineData("[DllImport(\"libc\")] internal static extern int close([MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.I1)] byte[] fd);", "incomplete", "parameter[0].MarshalAs.ArraySubType", "UnmanagedType.U1", "UnmanagedType.I1", "[DllImport(\"libc\")] static extern int close([MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.U1)] byte[] fd);")]
    // A ref can lead to the first of many bytes, but an out parameter is a single variable.
    [InlineData("[DllImport(\"libc\")] internal static extern int close(out byte fd);", "failed", "parameter[0]", "uint*", "out byte", "[DllImport(\"libc\")] static extern int close(uint* fd);")]
    [InlineData("[DllImport(\"libc\")] internal static extern int close(out byte fd);", "incomplete", "parameter[0]", "byte*", "out byte", "[DllImport(\"libc\")] static extern int close(byte* fd);")]
    [InlineData("[DllImport(\"libc\")] internal static extern int close(ref byte fd);", "incomplete", "parameter[0]", "uint*", "ref byte", "[DllImport(\"libc\")] static extern int close(uint* fd);")]
    [InlineData("[DllImport(\"libc\", CharSet = CharSet.Unicode)] internal static extern unsafe int close(char* fd);", "incomplete", "charSet", "CharSet.Ansi", "CharSet.Unicode", "[DllImport(\"libc\")] static extern int close(char* fd);")]
    // The same types behind a pointer, and the spelling of each side.
    [InlineData("[DllImport(\"libc\")] internal static extern unsafe int close(uint* fd);", "incomplete", "parameter[0]", "ref int", "uint*", "[DllImport(\"libc\")] static extern int close(ref int fd);")]
    [InlineData("[DllImport(\"libc\")] internal static extern unsafe int close(nint fd);", "incomplete", "parameter[0]", "byte[]", "nint", "[DllImport(\"libc\")] static extern int close(byte[] fd);")]
    [InlineData("[DllImport(\"libc\")] internal static extern unsafe int close(out nint fd);", "incomplete", "parameter[0]", "byte**", "out nint", "[DllImport(\"libc\")] static extern int close(byte** fd);")]
    [InlineData("[DllImport(\"libc\")] internal static extern unsafe int close(string[] fd);", "incomplete", "parameter[0]", "byte**", "string[] as ANSI", "[DllImport(\"libc\")] static extern int close(byte** fd);")]
    [InlineData("[DllImport(\"libc\")] internal static extern unsafe int close(out int fd);", "failed", "parameter[0]", "byte**", "out int", "[DllImport(\"libc\")] static extern int close(byte** fd);")]
    [InlineData("[DllImport(\"libc\")] internal static extern unsafe int close(bool* fd);", "incomplete", "parameter[0]", "byte*", "bool*", "[DllImport(\"libc\")] static extern int close(byte* fd);")]
    [InlineData("[DllImport(\"libc\")] internal static extern unsafe int close(int* fd);", "incomplete", "parameter[0]", "byte*", "int*", "[DllImport(\"libc\")] static extern int close(byte* fd);")]
    [InlineData("[DllImport(\"libc\")] internal static extern unsafe int close(int* fd);", "failed", "parameter[0]", "bool*", "int*", "[DllImport(\"libc\")] static extern int close(bool* fd);")]
    [InlineData("[DllImport(\"libc\")] internal static extern unsafe int close(long* fd);", "failed", "parameter[0]", "ref int", "long*", "[DllImport(\"libc\")] static extern int close(ref int fd);")]
    [InlineData("[DllImport(\"user32\")] internal static extern int close(nint fd);", "incomplete", "entryPoint", "\"closeW\"", "\"close\"", "[DllImport(\"user32\")] static extern int closeW(nint fd);")]
    [InlineData("[DllImport(\"libc\")] internal static extern int close([MarshalAs(UnmanagedType.U1)] bool fd);", "failed", "parameter[0]", "bool as four bytes", "bool as one byte", "[DllImport(\"libc\")] static extern int close([MarshalAs(UnmanagedType.Bool)] bool fd);")]
    public void Native_declarations_are_compared_by_meaning(string declaration, string result,
        string? property = null, string? expected = null, string? actual = null,
        string reference = "[DllImport(\"libc\", SetLastError = true)] internal static extern int close(int fd);")
    {
        using var project = new TemporaryComponent();
        string source = "using System.Runtime.InteropServices;\n" + Constants(declaration).Replace("static class", "static partial class");
        string name = AssurancePlanning.Scanner.ScanFile(source, "Constants.cs").Units
            .Single(unit => unit.Unit.Name.StartsWith("Probe.Constants.close(", StringComparison.Ordinal)).Unit.Name;
        JsonNode evidence = Single(Verify(project, source, Entry(name, "native-api-declaration-syntax", reference), tier: 2));

        Assert.Equal(result, evidence["result"]!.GetValue<string>());
        Assert.True(evidence["humanReviewRequired"]!.GetValue<bool>());
        if (property is not null)
        {
            JsonNode difference = Assert.Single(evidence["properties"]!.AsArray(), item => item!["name"]!.GetValue<string>() == property)!;
            Assert.Equal((result, expected, actual), (difference["result"]!.GetValue<string>(),
                difference["expected"]?.GetValue<string>(), difference["actual"]?.GetValue<string>()));
        }
    }

    [Theory(Timeout = 600000)]
    [InlineData("string text", "failed", "string as ANSI", null)]
    [InlineData("string text", "incomplete", "string", "[module: System.Runtime.InteropServices.DefaultCharSet(System.Runtime.InteropServices.CharSet.Unicode)]")]
    [InlineData("string text", "incomplete", "string", "[assembly: System.Runtime.CompilerServices.DisableRuntimeMarshalling]")]
    [InlineData("uint* text", "failed", "uint*", "[assembly: System.Runtime.CompilerServices.DisableRuntimeMarshalling]")]
    public void An_attribute_of_the_assembly_can_change_how_text_is_passed(string parameter, string result, string shown, string? attribute)
    {
        using var project = new TemporaryComponent();
        if (attribute is not null)
            project.Write("Assembly.cs", attribute + "\n");
        string source = Constants($"[System.Runtime.InteropServices.DllImport(\"libc\")] internal static extern unsafe int close({parameter});");
        JsonNode evidence = Single(Verify(project, source, Entry($"Probe.Constants.close({parameter.Split(' ')[0]})", "native-api-declaration-syntax",
            "[DllImport(\"libc\", CharSet = CharSet.Unicode)] static extern int close(string text);"), tier: 2));

        JsonNode property = Assert.Single(evidence["properties"]!.AsArray(), item => item!["name"]!.GetValue<string>() == "parameter[0]")!;
        Assert.Equal((result, "string as UTF-16", shown), (property["result"]!.GetValue<string>(), property["expected"]!.GetValue<string>(), property["actual"]!.GetValue<string>()));
        Assert.Equal(result == "failed" ? null
            : "The project uses DefaultCharSet or DisableRuntimeMarshalling, which change how .NET passes text and bool.", evidence["problem"]?.GetValue<string>());
    }

    [Theory(Timeout = 600000)]
    [InlineData(true, "reviewed", true)]
    [InlineData(true, "reviewed", false)]
    [InlineData(false, "watched", true)]
    [InlineData(false, "watched", false)]
    public void A_contradiction_fails_the_check_even_if_signed_or_exempt(bool signed, string namedValues, bool release)
    {
        using var project = new TemporaryComponent();
        string source = namedValues == "watched"
            ? Constants("public const int Limit = 43;").Replace($"    {Pending}\n    public", "    public")
            : Constants("public const int Limit = 43;");
        Verify(project, source, Constant("public const int Limit = 42;"), signed: signed || namedValues == "watched", namedValues: namedValues);
        var result = project.Run(release ? ["check", "--root", project.Root, "--release"] : ["check", "--root", project.Root]);

        Assert.Equal(1, result.Exit);
        string violation = Assert.Single(result.Output.Split('\n'), line => line.StartsWith("::error", StringComparison.Ordinal));
        int line = project.Read("Constants.cs").Split('\n').TakeWhile(text => !text.Contains("Limit = 43")).Count() + 1;
        Assert.StartsWith($"::error file=Constants.cs,line={line}::J12 Probe.Constants.Limit", violation);
        Assert.Contains("value is 43, and the reference says 42", violation);
        Assert.Contains("Test specification 1, test specification, §1", violation);
    }

    [Theory(Timeout = 600000)]
    [InlineData("verifierFingerprint", "sha256:0", "verifier")]
    [InlineData("rulesetVersion", "1.1.0", "ruleset 1.1.0")]
    [InlineData("referenceFingerprint", "sha256:0", "reference.json")]
    [InlineData("reviewer", "", "reviewer")]
    [InlineData("referenceFile", "missing.json", "missing.json")]
    [InlineData("unknown", "x", "unknown")]
    public void A_policy_that_cannot_be_applied_fails_the_check(string property, string value, string reason)
    {
        using var project = new TemporaryComponent();
        Assert.Equal(0, Exit(Verify(project, Constants("public const int Limit = 42;"), Constant("public const int Limit = 42;"), signed: true)));
        JsonObject policy = JsonNode.Parse(project.Read("verification.json"))!.AsObject();
        policy[property] = value;
        project.Write("verification.json", policy.ToJsonString());

        foreach (string[] args in new string[][] { ["--release"], [] })
        {
            var result = project.Run(["check", "--root", project.Root, .. args]);
            Assert.Equal(1, result.Exit);
            string violation = Assert.Single(result.Output.Split('\n'), line => line.StartsWith("::error", StringComparison.Ordinal));
            Assert.StartsWith("::error file=verification.json::J12 verification.json cannot be applied", violation);
            Assert.Contains(reason, violation);
        }
    }

    [Fact(Timeout = 600000)]
    public void A_missing_policy_file_fails_the_check()
    {
        using var project = new TemporaryComponent();
        Verify(project, Constants("public const int Limit = 42;"), Constant("public const int Limit = 42;"), signed: true);
        File.Delete(project.PathOf("verification.json"));
        var result = project.Run("check", "--root", project.Root);
        Assert.Equal(1, result.Exit);
        Assert.Contains("J12 verification.json cannot be applied", result.Output);
    }

    [Theory(Timeout = 600000)]
    [InlineData("public const int Limit = Base + 1; private const int Base = 41;")]
    [InlineData("public const int Other = 42;")]
    public void A_check_that_cannot_decide_leaves_a_signed_declaration_alone(string declaration)
    {
        using var project = new TemporaryComponent();
        string members = declaration.Replace("; private", $";\n    {Pending}\n    private");
        JsonObject check = Verify(project, Constants(members), Constant("public const int Limit = 42;"), signed: true);
        Assert.Equal("incomplete", Single(check)["result"]!.GetValue<string>());
        Assert.NotNull(Single(check)["problem"]);
        Assert.Equal(0, Exit(check));
    }

    [Theory(Timeout = 600000)]
    [InlineData("public const int Limit = 42;", "public const uint Other = 7;", "passed", "passed", 0)]
    [InlineData("public const int Limit = 41;", "public const uint Other = 7;", "failed", "passed", 1)]
    [InlineData("public const int Limit = 42;", "public const uint Other = 8;", "passed", "failed", 1)]
    public void A_policy_can_approve_several_catalogs(string first, string second, string firstResult, string secondResult, int violations)
    {
        using var project = new TemporaryComponent();
        string source = Constants($"public const int Limit = 42;\n    {Pending}\n    public const uint Other = 7;");
        Verify(project, source, Constant("public const int Limit = 42;"), signed: true);
        JsonObject check = Approve(project,
            ("references/limits.json", "Limit specification", 1, [Constant(first)]),
            ("references/others.json", "Vendor header", 2, [Entry("Probe.Constants.Other", "literal-constant-declaration", second)]));

        JsonNode verification = check["deterministicVerification"]!;
        Assert.Null(verification["problem"]);
        Assert.Equal([("references/limits.json", "Limit specification", 1), ("references/others.json", "Vendor header", 2)],
            verification["references"]!.AsArray().Select(reference => (reference!["file"]!.GetValue<string>(),
                reference["reference"]!.GetValue<string>(), reference["tier"]!.GetValue<int>())));
        Assert.All(verification["references"]!.AsArray(), reference => Assert.StartsWith("sha256:", reference!["fingerprint"]!.GetValue<string>()));
        Assert.Equal([("references/limits.json", firstResult), ("references/others.json", secondResult)],
            verification["results"]!.AsArray().Select(result => (result!["catalog"]!.GetValue<string>(), result["result"]!.GetValue<string>())));
        Assert.Equal(violations, check["violationCount"]!.GetValue<int>());
        if (violations == 1)
            Assert.Contains(firstResult == "failed" ? "Limit specification" : "Vendor header", check["violations"]![0]!["message"]!.GetValue<string>());
    }

    [Theory(Timeout = 600000)]
    [InlineData("public const int Limit = 42;", true)]
    [InlineData("public const int Limit = Base;", false)]
    public void A_constant_counts_for_a_release_only_if_every_catalog_agrees(string second, bool credit)
    {
        using var project = new TemporaryComponent();
        Verify(project, Constants("public const int Limit = 42;"), Constant("public const int Limit = 42;"));
        JsonObject check = Approve(project,
            ("first.json", "Specification", 1, [Constant("public const int Limit = 42;")]),
            ("second.json", "Header", 1, [Constant(second)]));

        Assert.Equal(credit ? 1 : 2, check["rules"]!["J11"]!.GetValue<int>());
        Assert.All(check["deterministicVerification"]!["results"]!.AsArray(),
            result => Assert.Equal(!credit, result!["humanReviewRequired"]!.GetValue<bool>()));
    }

    [Theory(Timeout = 600000)]
    [InlineData("""[{"file":"reference.json","fingerprint":"F"},{"file":"reference.json","fingerprint":"F"}]""", null, "twice")]
    [InlineData("""[{"file":"reference.json","fingerprint":"F"}]""", "reference.json", "not both")]
    [InlineData("""[{"fingerprint":"F"}]""", null, "names no file")]
    [InlineData("[]", null, "names no reference catalog")]
    [InlineData(null, null, "names no reference catalog")]
    [InlineData("""[{"file":"a\u0001b.json","fingerprint":"F"}]""", null, "'a\\u0001b.json' cannot be read. Expected a component-relative path")]
    public void A_policy_has_to_name_each_catalog_once(string? references, string? referenceFile, string reason)
    {
        using var project = new TemporaryComponent();
        Verify(project, Constants("public const int Limit = 42;"), Constant("public const int Limit = 42;"), signed: true);
        JsonObject policy = JsonNode.Parse(project.Read("verification.json"))!.AsObject();
        if (referenceFile is null)
            policy.Remove("referenceFile");
        string fingerprint = policy["referenceFingerprint"]!.GetValue<string>();
        if (referenceFile is null)
            policy.Remove("referenceFingerprint");
        if (references is not null)
            policy["references"] = JsonNode.Parse(references.Replace("\"F\"", $"\"{fingerprint}\""));
        project.Write("verification.json", policy.ToJsonString());

        var result = project.Run("check", "--root", project.Root);
        Assert.Equal(1, result.Exit);
        Assert.Contains(reason, result.Output);
    }

    [Theory(Timeout = 600000)]
    [InlineData("public const int Limit = Base + 1; private const int Base = 41;", "Probe.Constants.Limit", "The value uses 'Base'. Only literals, operators and built-in types can be compared.")]
    [InlineData("[System.Obsolete] public const int Limit = 42;", "Probe.Constants.Limit", "A constant with an attribute cannot be compared.")]
    [InlineData("public const System.Int32 Limit = 42;", "Probe.Constants.Limit", "The type 'System.Int32' is not written as a C# keyword.")]
    [InlineData("public const int Limit = \"a\";", "Probe.Constants.Limit", "The value is not a constant of type 'int'.")]
    [InlineData("public const int Limit = @\"\n\" == \"\\n\" ? 42 : 43;", "Probe.Constants.Limit", "The value depends on a line break of the file, which Git can change on checkout.")]
    [InlineData("public const int Limit = 42;\n#if DEBUG\n#endif", "Probe.Constants.Limit", "The file has a directive such as #if, which can change the code.")]
    [InlineData("public const int Limit = 42;", "Probe.Constants.Other", "The file has no declaration with this name.")]
    [InlineData("public const int Limit = 42;", "Probe.Constants.Limit", "The file is not covered or cannot be read.", "Uncovered.cs")]
    [InlineData("public const int Limit = 42;", "Probe.Constants.Limit", "HAIRS reads this file as part of Probe, but the entry names Other.", "Constants.cs", "Other")]
    public void An_incomplete_check_says_why(string declaration, string subject, string reason, string file = "Constants.cs", string assembly = "Probe")
    {
        using var project = new TemporaryComponent();
        string members = declaration.Replace("; private", $";\n    {Pending}\n    private");
        JsonObject check = Verify(project, Constants(members), new
        {
            file, assembly, subject, scope = "literal-constant-declaration", locator = "§1", declaration = "public const int Limit = 42;",
        });

        Assert.Equal("incomplete", Single(check)["result"]!.GetValue<string>());
        Assert.Equal(reason, Single(check)["problem"]!.GetValue<string>());
        Assert.Contains("    " + reason, project.Run("check", "--root", project.Root).Output);
    }

    // Other code can give these names another meaning, for example with "using nint = System.Int32;".
    [Theory(Timeout = 600000)]
    [InlineData("public const nint Limit = 42;")]
    [InlineData("public const nuint Limit = 42;")]
    [InlineData("public const long Limit = (nint)42;")]
    [InlineData("public const int Limit = sizeof(nint) == 0 ? 0 : 42;", "incomplete")]
    public void A_name_that_other_code_can_define_never_replaces_a_signature(string declaration, string result = "passed")
    {
        using var project = new TemporaryComponent();
        JsonObject check = Verify(project, Constants(declaration), Constant(declaration));
        Assert.Equal(result, Single(check)["result"]!.GetValue<string>());
        Assert.True(Single(check)["humanReviewRequired"]!.GetValue<bool>());
        Assert.Equal(2, check["rules"]!["J11"]!.GetValue<int>());
    }

    [Theory(Timeout = 600000)]
    [InlineData("\"e\u0301\"", "\"\u00e9\"", "value is \"e\\u0301\", and the reference says \"\\u00E9\"")]
    [InlineData("\"a\u202eb\"", "\"ab\"", "value is \"a\\u202Eb\", and the reference says \"ab\"")]
    [InlineData("\"p\u0430y\"", "\"pay\"", "value is \"p\\u0430y\", and the reference says \"pay\"")]
    public void A_difference_that_nobody_can_see_is_spelled_out(string value, string reference, string expected)
    {
        using var project = new TemporaryComponent();
        Verify(project, Constants($"public const string Limit = {value};"), Constant($"public const string Limit = {reference};"));
        var result = project.Run("check", "--root", project.Root);
        Assert.Contains(expected, result.Output);
        Assert.DoesNotContain(value, result.Output, StringComparison.Ordinal);
    }

    [Theory(Timeout = 600000)]
    [InlineData("", "passed", null)]
    [InlineData(" + Other", "incomplete", "The value uses 'Other'. Only literals, operators and built-in types can be compared.")]
    public void A_value_that_generated_code_joins_from_many_parts_can_be_read(string more, string result, string? problem)
    {
        using var project = new TemporaryComponent();
        string parts = string.Join(" + ", Enumerable.Repeat("\"a\"", 20000));
        JsonNode evidence = Single(Verify(project, Constants($"public const string Limit = {parts}{more};"),
            Constant($"public const string Limit = \"{new string('a', 20000)}\";")));
        Assert.Equal((result, problem), (evidence["result"]!.GetValue<string>(), evidence["problem"]?.GetValue<string>()));
    }

    [Fact(Timeout = 600000)]
    public void A_difference_in_a_long_value_is_shown()
    {
        using var project = new TemporaryComponent();
        string same = new('a', 500), rest = new('c', 500);
        Verify(project, Constants($"public const string Limit = \"{same}1{rest}\";"), Constant($"public const string Limit = \"{same}2{rest}\";"));
        string violation = project.Run("check", "--root", project.Root).Output.Split('\n').Single(line => line.StartsWith("::error", StringComparison.Ordinal));
        Assert.Matches("value is \\.\\.\\.a+1c+\\.\\.\\., and the reference says \\.\\.\\.a+2c+\\.\\.\\.", violation);
        Assert.True(violation.Length < 700, violation);
    }

    // A CI server reads a line that starts with "::" as a command, so nothing from a file may start one.
    [Theory(Timeout = 600000)]
    [InlineData("public const string Limit = $@\"\n::stop-commands::x\n\";")]
    [InlineData("public const string Limit = Other + @\"\n::stop-commands::x\n\";")]
    [InlineData("public const string Limit = \"\\n::stop-commands::x\\n\";")]
    public void Text_from_a_file_never_starts_a_line_of_its_own(string declaration)
    {
        using var project = new TemporaryComponent();
        Verify(project, Constants(declaration), Constant("public const string Limit = \"a\";"));
        JsonObject catalog = JsonNode.Parse(project.Read("reference.json"))!.AsObject();
        Assert.DoesNotContain(Lines(), line => line.StartsWith("::stop", StringComparison.Ordinal));

        // An unapproved catalog, whose name and version are printed as well.
        catalog["reference"] = "a\n::stop-commands::x\n";
        catalog["version"] = "\u001b[2J";
        project.Write("reference.json", catalog.ToJsonString());
        Assert.DoesNotContain(Lines(), line => line.StartsWith("::stop", StringComparison.Ordinal) || line.Contains('\u001b'));

        string[] Lines() => project.Run("check", "--root", project.Root).Output.Split('\n');
    }

    [Fact(Timeout = 600000)]
    public void A_difference_that_cannot_be_judged_is_listed_but_stops_nothing()
    {
        using var project = new TemporaryComponent();
        Verify(project, Constants("internal const long Limit = 42;"), Constant("public const int Limit = 42;"), signed: true);
        var result = project.Run("check", "--root", project.Root, "--release");
        Assert.Equal(0, result.Exit);
        Assert.Contains("    HAIRS cannot judge every difference.", result.Output);
        Assert.Contains("    accessibility: incomplete (expected public, found internal)", result.Output);
        Assert.Contains("    type: incomplete (expected int, found long)", result.Output);
    }

    [Fact(Timeout = 600000)]
    public void An_ambiguous_check_says_why()
    {
        using var project = new TemporaryComponent();
        Verify(project, Constants("public const int Limit = 42;"), Constant("public const int Limit = 42;"));
        JsonObject check = Approve(project, ("reference.json", "Specification", 1,
            [Constant("public const int Limit = 42;"), Constant("public const int Limit = 42;")]));
        Assert.All(check["deterministicVerification"]!["results"]!.AsArray(), result =>
        {
            Assert.Equal("ambiguous", result!["result"]!.GetValue<string>());
            Assert.Equal("reference.json has several entries for this declaration.", result["problem"]!.GetValue<string>());
        });
    }

    [Theory(Timeout = 600000)]
    [InlineData("reviewed")]
    [InlineData("watched")]
    public void The_report_lists_imports_and_constants_without_a_reference(string namedValues)
    {
        using var project = new TemporaryComponent();
        string[] members =
        [
            "public const int Limit = 42;",
            "private const string Name = \"a\";",
            "private static readonly int Field = 1;",
            "[DllImport(\"libc\")] private static extern int close(int fd);",
            "[System.Runtime.InteropServices.LibraryImportAttribute(\"libc\")] private static partial int open(int fd);",
            "private static int Add(int value) => value;",
        ];
        string source = "using System.Runtime.InteropServices;\n" + Constants(string.Join("\n    ", members.Select((member, index) =>
            index == 0 || namedValues == "watched" && member.Contains("const") ? member : $"{Pending}\n    {member}")))
            .Replace("static class", "static partial class");
        if (namedValues == "watched")
            source = source.Replace($"{Pending}\n    public const", "public const");
        JsonObject check = Verify(project, source, Constant("public const int Limit = 42;"), namedValues: namedValues);

        string[] lines = project.Read("Constants.cs").Split('\n');
        Assert.Equal(
            [("Probe.Constants.Name", "constant"), ("Probe.Constants.close(int)", "import"), ("Probe.Constants.open(int)", "import")],
            check["deterministicVerification"]!["withoutReference"]!.AsArray().Select(item =>
            {
                Assert.Equal("Constants.cs", item!["file"]!.GetValue<string>());
                Assert.Equal("Probe", item["assembly"]!.GetValue<string>());
                string subject = item["subject"]!.GetValue<string>();
                Assert.Contains(subject.Split('.', '(')[2], lines[item["line"]!.GetValue<int>() - 1]);
                return (subject, item["kind"]!.GetValue<string>());
            }));
        Assert.Contains("  Without a reference: 2 imports and 1 constant (listed in the JSON report)", project.Run("check", "--root", project.Root).Output);
    }

    [Fact(Timeout = 600000)]
    public void The_report_names_the_runtime()
    {
        using var project = new TemporaryComponent();
        JsonObject check = Verify(project, Constants("public const int Limit = 42;"), Constant("public const int Limit = 42;"));
        Assert.Equal(System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription,
            check["deterministicVerification"]!["runtime"]!.GetValue<string>());
    }

    [Fact(Timeout = 600000)]
    public void The_review_wizard_shows_the_result_for_each_declaration()
    {
        using var project = new TemporaryComponent();
        PrepareFiveResults(project);
        Assert.Equal(0, Wizard(project, "--prepare").Exit);

        string output = Wizard(project, "--review", "d\nPilotReviewer\n\n" + string.Concat(Enumerable.Repeat("d\n\n", 5))).Output;
        string[] shown = [.. System.Text.RegularExpressions.Regex.Split(output, @"^\[(?=\d+/6\] )", System.Text.RegularExpressions.RegexOptions.Multiline).Skip(1)];
        Assert.Equal(6, shown.Length);
        Assert.DoesNotContain("Reference check", shown[0]);
        Assert.Contains("Reference check: passed (Test specification 1, §1). A release needs no signature here.", shown[1]);
        Assert.Contains("  Matches: accessibility, type, name, value", shown[1]);
        Assert.Contains("Reference check: failed (Test specification 1, §2)", shown[2]);
        Assert.Contains("  Matches: accessibility, type, name", shown[2]);
        Assert.Contains("  value: failed (expected 42, found 43)", shown[2]);
        Assert.Contains("Reference check: incomplete (Test specification 1, §3)", shown[3]);
        Assert.Contains("  The value uses 'Right'. Only literals, operators and built-in types can be compared.", shown[3]);
        Assert.Contains("Reference check: none, because no catalog has an entry for this constant.", shown[4]);
        Assert.Contains("Reference check: none, because no catalog has an entry for this import.", shown[5]);
    }

    [Theory(Timeout = 600000)]
    [InlineData(false)]
    [InlineData(true)]
    public void The_review_wizard_starts_with_everything_that_stops_the_check(bool unusable)
    {
        using var project = new TemporaryComponent();
        PrepareFiveResults(project, signed: true);
        if (unusable)
            project.Write("verification.json", project.Read("verification.json").Replace(DeterministicVerification.RulesetVersion, "1.1.0"));
        Assert.Equal(0, Wizard(project, "--prepare").Exit);

        // Everything is signed, so no question would mention these.
        string output = Wizard(project, "--review", "x\n").Output;
        Assert.Contains("0 awaiting a decision", output);
        if (unusable)
        {
            Assert.Contains("J12 verification.json cannot be applied", output);
            Assert.DoesNotContain("Reference checks:", output);
        }
        else
        {
            Assert.Contains("Reference checks: 1 passed, 1 failed, 1 incomplete, 0 ambiguous. Without a reference: 1 import and 1 constant.", output);
            Assert.Contains("Constants.cs(", output);
            Assert.Contains("J12 Probe.Constants.Wrong contradicts its approved reference", output);
        }
    }

    [Theory(Timeout = 600000)]
    [InlineData("Release", "Reference check: passed")]
    [InlineData("Debug", "The file has no method with this name in the selected build.")]
    [InlineData(null, "The code depends on the configuration. Select one with --configuration.")]
    public void The_review_wizard_and_status_check_the_selected_build(string? configuration, string expected)
    {
        const string interop = "global::System.Runtime.InteropServices.";
        using var project = new TemporaryComponent();
        project.WriteBytes("Windows.Win32.winmd", Win32PInvokeTests.Metadata.Value);
        project.Write("docs.md", "Test snapshot: last error is available on failure.");
        string source = Constants($$"""
            [{{interop}}DllImport("kernel32.dll", SetLastError = true)] internal static extern int CloseHandle(nint handle);
            """).Replace($"    {Pending}\n    [", $"#if RELEASE\n    {Pending}\n    [").Replace(";\n}", ";\n#endif\n}");
        Verify(project, source, Win32Entry(project, "Probe.Constants.CloseHandle(nint)"));
        string[] build = configuration is null ? [] : ["--configuration", configuration];
        Assert.Equal(0, Wizard(project, "--prepare").Exit);

        string review = Wizard(project, "--review", "d\nPilotReviewer\n\nd\n\n", build).Output;
        Assert.Contains(expected, review);
        if (configuration == "Release")
        {
            Assert.Contains("  Matches: library, entryPoint, callingConvention, setLastError, signature", review);
            Assert.Contains("  Other type, same storage: signature.return (int for BOOL), signature.parameter[0] (nint for HANDLE)", review);
            Assert.DoesNotContain("A release needs no signature here", review);
        }

        string counts = configuration == "Release" ? "1 passed, 0 failed, 0 incomplete, 0 ambiguous" : "0 passed, 0 failed, 1 incomplete, 0 ambiguous";
        Assert.Contains("Reference checks: " + counts, review);
        Assert.Contains("  References:      " + counts, project.Run(["status", "--root", project.Root, .. build]).Output);
        string finalized = Wizard(project, "--finalize", args: build).Output;
        Assert.Equal(2, finalized.Split("  Results: " + counts).Length - 1);
    }

    // The names come from a scan that sees DEBUG and RELEASE code, but only one of them is in a build.
    [Theory(Timeout = 600000)]
    [InlineData("#if DEBUG", "#else", "#endif", "")]
    [InlineData("#if DEBUG", "#endif\n#if RELEASE", "#endif", "")]
    [InlineData("#if DEBUG", "#endif\n#if RELEASE", "#endif", "#2")]
    public void A_contradiction_is_reported_where_the_selected_build_declares_it(string open, string middle, string close, string number)
    {
        const string import = "[global::System.Runtime.InteropServices.DllImport(\"kernel32.dll\", SetLastError = true)] internal static extern int CloseHandle(nint handle);";
        using var project = new TemporaryComponent();
        project.WriteBytes("Windows.Win32.winmd", Win32PInvokeTests.Metadata.Value);
        project.Write("docs.md", "Test snapshot: last error is available on failure.");
        string source = Constants("PLACE").Replace($"    {Pending}\n    PLACE",
            $"{open}\n    {Pending}\n    {import}\n{middle}\n    {Pending}\n    {import.Replace("true", "false")}\n{close}");
        Verify(project, source, Win32Entry(project, "Probe.Constants.CloseHandle(nint)" + number));

        var release = project.Run("check", "--root", project.Root, "--configuration", "Release");
        int line = project.Read("Constants.cs").Split('\n').TakeWhile(text => !text.Contains("SetLastError = false")).Count() + 1;
        Assert.Contains($"::error file=Constants.cs,line={line}::J12 Probe.Constants.CloseHandle(nint){number} contradicts", release.Output);

        var debug = project.Run("check", "--root", project.Root, "--configuration", "Debug");
        Assert.Contains(number.Length == 0 ? "[win32-pinvoke] passed" : "The file has no method with this name in the selected build.", debug.Output);

        // The wizard shows the declaration of the scan, so it says if the result belongs to the other one.
        Assert.Equal(0, Wizard(project, "--prepare").Exit);
        string review = Wizard(project, "--review", "d\nPilotReviewer\n\nd\n\nd\n\n", ["--configuration", "Release"]).Output;
        Assert.Contains("Reference check: failed", review);
        Assert.Equal(number.Length == 0, review.Contains($" for line {line}, which the selected build contains instead"));
    }

    // Git changes the line endings of a text file on checkout. The content that a person approved is the same.
    [Theory(Timeout = 600000)]
    [InlineData("\n", "\r\n")]
    [InlineData("\r\n", "\n")]
    public void Pins_hold_in_a_checkout_with_other_line_endings(string pinned, string checkedOut)
    {
        using var project = new TemporaryComponent();
        project.WriteBytes("Windows.Win32.winmd", Win32PInvokeTests.Metadata.Value);
        project.Write("docs.md", "Test snapshot.\nLast error is available on failure.\n".Replace("\n", pinned));
        const string import = "[global::System.Runtime.InteropServices.DllImport(\"kernel32.dll\", SetLastError = true)] internal static extern int CloseHandle(nint handle);";
        Verify(project, Constants(import), Win32Entry(project, "Probe.Constants.CloseHandle(nint)"));
        project.Write("reference.json", JsonNode.Parse(project.Read("reference.json"))!.ToJsonString(new JsonSerializerOptions { WriteIndented = true, NewLine = pinned }));
        JsonObject policy = JsonNode.Parse(project.Read("verification.json"))!.AsObject();
        policy["referenceFingerprint"] = DeterministicVerification.Fingerprint(project.ReadBytes("reference.json"));
        project.Write("verification.json", policy.ToJsonString());
        Assert.Contains("  Results: 1 passed", project.Run("check", "--root", project.Root).Output);

        foreach (string file in new[] { "reference.json", "docs.md" })
            project.Write(file, project.Read(file).Replace("\r\n", "\n").Replace("\n", checkedOut));
        var result = project.Run("check", "--root", project.Root);
        Assert.Contains("  Results: 1 passed", result.Output);
        Assert.Equal(0, result.Exit);

        // Every checkout names the same fingerprint, so approving it once is enough.
        project.Write("reference.json", project.Read("reference.json").Replace("Test specification", "Another specification"));
        string windows = Named(checkedOut), linux = Named(pinned);
        Assert.Equal(windows, linux);

        string Named(string lineEnding)
        {
            project.Write("reference.json", project.Read("reference.json").Replace("\r\n", "\n").Replace("\n", lineEnding));
            string output = project.Run("check", "--root", project.Root).Output;
            Assert.Contains("It does not approve the current content of reference.json", output);
            return System.Text.RegularExpressions.Regex.Match(output, "Catalog reference.json: (sha256:[0-9a-f]{64})").Groups[1].Value;
        }
    }

    [Theory(Timeout = 600000)]
    [InlineData("Windows.Win32.winmd", 1)]
    [InlineData("docs.md", 2)]
    public void A_missing_pinned_file_is_noticed_even_if_an_entry_is_ambiguous(string file, int entries)
    {
        using var project = new TemporaryComponent();
        project.WriteBytes("Windows.Win32.winmd", Win32PInvokeTests.Metadata.Value);
        project.Write("docs.md", "Test snapshot.");
        const string import = "[global::System.Runtime.InteropServices.DllImport(\"kernel32.dll\", SetLastError = true)] internal static extern int CloseHandle(nint handle);";
        Verify(project, Constants(import), Win32Entry(project, "Probe.Constants.CloseHandle(nint)"));
        Approve(project, ("reference.json", "Specification", 2,
            [.. Enumerable.Repeat(Win32Entry(project, "Probe.Constants.CloseHandle(nint)"), entries)]));
        File.Delete(project.PathOf(file));

        string violation = Assert.Single(project.Run("check", "--root", project.Root).Output.Split('\n'), line => line.StartsWith("::error", StringComparison.Ordinal));
        Assert.StartsWith($"::error file=reference.json::J12 reference.json cannot be applied in full, so {entries} of its entries could not be compared. " +
            $"The pinned file '{file}' does not exist.", violation);
    }

    // The generated reports must not use such words for a review that nobody made (J9).
    [Theory(Timeout = 600000)]
    [InlineData("approved-references.json")]
    [InlineData("references/verified.json")]
    [InlineData("human-approval.json")]
    public void A_policy_can_have_any_name(string name)
    {
        using var project = new TemporaryComponent();
        Verify(project, Constants("public const int Limit = 42;"), Constant("public const int Limit = 42;"), signed: true);
        project.Write(name, project.Read("verification.json"));
        project.Write("hairs.config.json", project.Read("hairs.config.json").Replace("verification.json", name));
        Assert.Equal(0, project.Run("generate", "--root", project.Root).Exit);
        var result = project.Run("check", "--root", project.Root, "--release");
        Assert.True(result.Exit == 0, result.Output);
    }

    [Theory(Timeout = 600000)]
    [InlineData("d", 0)]
    [InlineData("f", 1)]
    [InlineData("q", 1)]
    public void Finalization_does_not_succeed_while_a_finding_is_open(string decision, int exit)
    {
        using var project = new TemporaryComponent();
        // The reference matches, so the release check alone would pass.
        Verify(project, Constants("public const int Limit = 42;"), Constant("public const int Limit = 42;"));
        Assert.Equal(0, Wizard(project, "--prepare").Exit);
        Wizard(project, "--review", $"a\nPilotReviewer\n\n{decision}\nThe reference is out of date\n");
        var result = Wizard(project, "--finalize");
        Assert.Contains(": no violations (release).", result.Output);
        Assert.Equal(exit == 1, result.Output.Contains("The review is not finished while a finding or question is open. Use --review --revisit to decide it."));
        Assert.Equal(exit, result.Exit);
    }

    [Theory(Timeout = 600000)]
    [InlineData("int CloseHandle(uint handle)", "signature.parameter[0] is uint, and the reference says HANDLE (Windows has as many bytes as a pointer here, and the code has 4 bytes).")]
    [InlineData("long CloseHandle(nint handle)", "signature.return is long, and the reference says BOOL (Windows has 4 bytes here, and the code has 8 bytes).")]
    public void A_contradiction_names_types_as_in_CSharp(string declaration, string expected)
    {
        using var project = new TemporaryComponent();
        project.WriteBytes("Windows.Win32.winmd", Win32PInvokeTests.Metadata.Value);
        project.Write("docs.md", "Test snapshot.");
        string source = Constants("[global::System.Runtime.InteropServices.DllImport(\"kernel32.dll\", SetLastError = true)] internal static extern " + declaration + ";");
        Verify(project, source, Win32Entry(project, "Probe.Constants.CloseHandle(" + declaration.Split('(')[1].Split(' ')[0] + ")"));
        Assert.Contains(expected, project.Run("check", "--root", project.Root).Output);
    }

    // Rust and Zig call a byte u8, and HAIRS uses the same letters for eight bytes.
    [Fact(Timeout = 600000)]
    public void A_name_from_the_code_is_shown_as_written()
    {
        using var project = new TemporaryComponent();
        project.WriteBytes("Windows.Win32.winmd", Win32PInvokeTests.Metadata.Value);
        project.Write("docs.md", "Test snapshot.");
        string source = Constants("[global::System.Runtime.InteropServices.DllImport(\"kernel32.dll\", SetLastError = true)] internal static extern unsafe int CloseHandle(u8* handle);") +
            "\npublic struct u8 { public int first; }";
        Verify(project, source, Win32Entry(project, "Probe.Constants.CloseHandle(u8*)"));
        string output = project.Run("check", "--root", project.Root).Output;
        Assert.Contains("signature.parameter[0]: incomplete (expected HANDLE, found u8*). u8* can have the size of HANDLE, but only one of them is a struct.", output);
    }

    internal static object Win32Entry(TemporaryComponent project, string subject)
    {
        return new
        {
            file = "Constants.cs", assembly = "Probe", subject, scope = "win32-pinvoke", locator = "CloseHandle",
            win32 = new
            {
                metadata = new { file = "Windows.Win32.winmd", version = "test", fingerprint = Pin("Windows.Win32.winmd") },
                metadataType = "Windows.Win32.Foundation.Apis",
                entryPoint = "CloseHandle",
                documentation = new { file = "docs.md", version = "test", fingerprint = Pin("docs.md"), locator = "docs.md#-returns", setLastError = true },
            },
        };

        string Pin(string path) => DeterministicVerification.Fingerprint(project.ReadBytes(path));
    }

    [Theory(Timeout = 600000)]
    [InlineData("--prepare", "--configuration", "Release", "require --review or --finalize")]
    [InlineData("--preview", "--platform", "x64", "require --review or --finalize")]
    [InlineData("--review", "--target-framework", "net10.0;", "--target-framework needs a target framework moniker")]
    public void The_review_wizard_refuses_a_build_it_cannot_use(string mode, string option, string value, string reason)
    {
        using var project = new TemporaryComponent();
        PrepareFiveResults(project);
        var result = Wizard(project, mode, args: [option, value]);
        Assert.Equal(2, result.Exit);
        Assert.Contains(reason, result.Error);
    }

    [Theory(Timeout = 600000)]
    [InlineData(false)]
    [InlineData(true)]
    public void Status_counts_the_results(bool unusable)
    {
        using var project = new TemporaryComponent();
        PrepareFiveResults(project);
        if (unusable)
            project.Write("verification.json", "{}");
        var status = project.Run("status", "--root", project.Root);
        Assert.Equal(0, status.Exit);
        if (unusable)
        {
            Assert.Contains("  References:      not compared, because verification.json cannot be applied ('check' says why)", status.Output);
            Assert.DoesNotContain("No reference:", status.Output);
        }
        else
        {
            Assert.Contains("  References:      1 passed, 1 failed, 1 incomplete, 0 ambiguous", status.Output);
            Assert.Contains("  No reference:    1 import and 1 constant", status.Output);
        }
    }

    [Theory(Timeout = 600000)]
    [InlineData(true)]
    [InlineData(false)]
    public void The_generated_reports_name_the_policy(bool policy)
    {
        using var project = new TemporaryComponent();
        PrepareFiveResults(project);
        if (!policy)
        {
            project.Write("hairs.config.json", project.Read("hairs.config.json").Replace("\"verificationPolicy\": \"verification.json\",", ""));
            Assert.Equal(0, project.Run("generate", "--root", project.Root).Exit);
        }

        string report = project.Read("CODE-ASSURANCE.md"), record = project.Read("HUMAN_REVIEW.md");
        Assert.Equal(policy, report.Contains("compares declarations with the references of the component's verification policy"));
        Assert.Equal(policy, report.Contains("A constant that matches its reference needs no decision for\na release"));
        Assert.Equal(policy, record.Contains("A low-risk constant that matches its reference needs none."));
        Assert.DoesNotContain("sha256:", report + record);
    }

    /// <summary>Constants that pass, fail, cannot be compared and have no reference, and an import without one.</summary>
    private static void PrepareFiveResults(TemporaryComponent project, bool signed = false)
    {
        string source = Constants(string.Join($"\n    {Pending}\n    ", "public const int Right = 42;", "public const int Wrong = 43;",
            "public const int Computed = Right + 1;", "public const int Unknown = 7;",
            "[System.Runtime.InteropServices.DllImport(\"libc\")] private static extern int close(int fd);"));
        Verify(project, source, Constant("public const int Right = 42;", "Right"), signed: signed);
        Approve(project, ("reference.json", "Test specification", 1,
            [Named("Right", "§1"), Named("Wrong", "§2"), Named("Computed", "§3")]));

        static object Named(string name, string locator) => new
        {
            file = "Constants.cs", assembly = "Probe", subject = "Probe.Constants." + name, scope = "literal-constant-declaration",
            locator, declaration = $"public const int {name} = 42;",
        };
    }

    internal static (int Exit, string Output, string Error) Wizard(TemporaryComponent project, string mode, string input = "", string[]? args = null)
    {
        using var reader = new StringReader(input);
        using var output = new StringWriter();
        using var error = new StringWriter();
        int exit = AssuranceCommand.RunWizard([mode, "--root", project.Root, .. args ?? []], reader, output, error);
        return (exit, output.ToString(), error.ToString());
    }

    /// <summary>Writes several catalogs and a policy that approves them.</summary>
    internal static JsonObject Approve(TemporaryComponent project, params (string File, string Reference, int Tier, object[] Entries)[] catalogs)
    {
        foreach (var (file, reference, tier, entries) in catalogs)
            project.Write(file, JsonSerializer.Serialize(new { schema = 1, reference, version = "1", tier, entries }));
        JsonObject policy = JsonNode.Parse(project.Read("verification.json"))!.AsObject();
        policy.Remove("referenceFile");
        policy.Remove("referenceFingerprint");
        policy["references"] = new JsonArray([.. catalogs.Select(catalog => new JsonObject
        {
            ["file"] = catalog.File,
            ["fingerprint"] = DeterministicVerification.Fingerprint(project.ReadBytes(catalog.File)),
        })]);
        project.Write("verification.json", policy.ToJsonString());
        return JsonNode.Parse(project.Run("check", "--root", project.Root, "--release", "--json", "-").Output)!.AsObject();
    }

    private static int Exit(JsonObject check) => check["violationCount"]!.GetValue<int>() == 0 ? 0 : 1;

    internal const string Pending = "// Hairs-AI: Origin=AI; IP=None; Security=Low; Resources=0; Fingerprint=TBF\n    // Hairs-Human: PENDING";

    internal static string Constants(string members, string block = Pending) =>
        $"namespace Probe;\n\n    {block}\npublic static class Constants\n{{\n    {block}\n    {members}\n}}\n";

    private static object Constant(string declaration, string name = "Limit") =>
        Entry("Probe.Constants." + name, "literal-constant-declaration", declaration);

    private static object Entry(string subject, string scope, string declaration) => new
    {
        file = "Constants.cs", assembly = "Probe", subject, scope, locator = "test specification, §1", declaration,
    };

    internal static JsonNode Single(JsonObject check) =>
        Assert.Single(check["deterministicVerification"]!["results"]!.AsArray())!;

    /// <summary>Checks one source file under a policy that approves the catalog and this verifier.</summary>
    internal static JsonObject Verify(TemporaryComponent project, string source, object entry, int tier = 1,
        bool signed = false, string namedValues = "reviewed")
    {
        project.Project("Probe.csproj");
        project.Write("hairs.config.json", """
            {
              "schema": 1,
              "projects": ["Probe.csproj"],
              "namedValues": "reviewed",
              "verificationPolicy": "verification.json",
              "spdx": {"copyright": ["2026 HAIRS contributors"], "license": "Apache-2.0"}
            }
            """.Replace("reviewed", namedValues));
        project.Write("Constants.cs", source);
        Assert.Equal(0, project.Run("generate", "--root", project.Root).Exit);
        if (signed)
        {
            project.Write("Constants.cs", project.Read("Constants.cs").Replace("PENDING", "EB"));
            Assert.Equal(0, project.Run("generate", "--root", project.Root).Exit);
        }
        project.Write("reference.json", JsonSerializer.Serialize(new
        {
            schema = 1, reference = "Test specification", version = "1", tier, entries = new[] { entry },
        }));

        var policy = new JsonObject
        {
            ["schema"] = 1,
            ["reviewer"] = "Test Reviewer",
            ["rulesetVersion"] = DeterministicVerification.RulesetVersion,
            ["referenceFile"] = "reference.json",
            ["referenceFingerprint"] = DeterministicVerification.Fingerprint(project.ReadBytes("reference.json")),
        };
        project.Write("verification.json", policy.ToJsonString());
        policy["verifierFingerprint"] = Check()["deterministicVerification"]!["verifierFingerprint"]!.GetValue<string>();
        project.Write("verification.json", policy.ToJsonString());
        return Check();

        JsonObject Check() => JsonNode.Parse(project.Run("check", "--root", project.Root, "--release", "--json", "-").Output)!.AsObject();
    }
}
