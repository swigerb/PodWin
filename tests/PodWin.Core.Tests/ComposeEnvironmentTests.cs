using PodWin.Compose;
using YamlDotNet.RepresentationModel;

namespace PodWin.Core.Tests;

public sealed class ComposeEnvironmentTests
{
    [Fact]
    public async Task IntegratedFilesHaveSeparateInterpolationAndContainerPrecedence()
    {
        var files = new MemoryFiles(new()
        {
            ["project-first"] = "TAG=first\nOVERRIDE=from-file\nFROM_PROJECT=project\nUNSET=file\nEMPTY=file",
            ["project-last"] = "TAG=last\nCOPY=$TAG\nOVERRIDE=ignored\nNULL_BLOCK=ignored",
            ["service-first"] = "TAG=container\nOVERRIDE=first\nUNSET=first\nEMPTY=first\nKEEP=first",
            ["service-last"] = "OVERRIDE=last\nCOPY_KEEP=$KEEP\nKEEP=last\nONLY_CONTAINER=secret-container\nFILE_UNSET"
        });
        const string yaml = """
            services:
              web:
                image: app:${COPY}
                env_file: [service-first, service-last]
                environment:
                  OVERRIDE: explicit
                  FROM_PROJECT:
                  UNSET:
                  EMPTY: ''
                  NULL_BLOCK:
                  LITERAL_NULL: 'null'
                  LITERAL_EMPTY: ${MISSING-}
                ports: ["8080:80"]
            x-unknown: ${OVERRIDE}
            """;
        var result = await ComposeParser.ParseProjectAsync(yaml, Input(files,
            ["project-first", "project-last"], new()
            {
                ["OVERRIDE"] = "supplied", ["UNSET"] = null, ["NULL_BLOCK"] = null
            }));
        Assert.Null(result.Error);
        var document = Assert.IsType<ComposeDocument>(result.Document);
        var service = document.Services["web"];
        Assert.Equal("app:last", service.Image);
        Assert.Equal("supplied", Assert.IsType<YamlScalarNode>(document.UnknownKeys["x-unknown"]).Value);
        Assert.Equal("explicit", service.ContainerEnvironment["OVERRIDE"].Value);
        Assert.Equal("project", service.ContainerEnvironment["FROM_PROJECT"].Value);
        Assert.Null(service.ContainerEnvironment["UNSET"].Value);
        Assert.Null(service.ContainerEnvironment["NULL_BLOCK"].Value);
        Assert.Null(service.ContainerEnvironment["FILE_UNSET"].Value);
        Assert.Equal("", service.ContainerEnvironment["EMPTY"].Value);
        Assert.Equal("", service.ContainerEnvironment["LITERAL_EMPTY"].Value);
        Assert.Equal("null", service.ContainerEnvironment["LITERAL_NULL"].Value);
        Assert.Equal("container", service.ContainerEnvironment["TAG"].Value);
        Assert.Equal("last", service.ContainerEnvironment["KEEP"].Value);
        Assert.Equal("first", service.ContainerEnvironment["COPY_KEEP"].Value);
        Assert.False(service.ContainerEnvironment.ContainsKey("COPY"));
        Assert.Equal(new ComposeSourceLocation("services[0].env_file[1]", 3, 6),
            service.ContainerEnvironment["KEEP"].Location);
        Assert.Equal(new ComposeSourceLocation("compose.yaml", 6, 17),
            service.ContainerEnvironment["OVERRIDE"].Location);
        Assert.Equal(4, files.Reads.Count);
        Assert.Contains("environment", service.UnknownKeys.Keys);
        Assert.Contains("env_file", service.UnknownKeys.Keys);
        Assert.Contains("ports", service.UnknownKeys.Keys);
        Assert.False(document.IsExecutionReady);
    }

    [Fact]
    public async Task ServiceEnvironmentListAndOptionalFilesResolveWithoutHostInheritance()
    {
        var files = new MemoryFiles(new() { ["service"] = "KEEP=file\nREMOVE=file\nHOST=file" });
        const string yaml = """
            services:
              web:
                env_file:
                  - path: absent
                    required: false
                  - service
                environment: [KEEP=, REMOVE, HOST, PASSED, 'VALUE=${INPUT:-fallback}', DUP=first, DUP=last]
            """;
        var result = await ComposeParser.ParseProjectAsync(yaml, Input(files, [],
            new() { ["PASSED"] = "explicit", ["HOST"] = null }));
        Assert.Null(result.Error);
        var environment = result.Document!.Services["web"].ContainerEnvironment;
        Assert.Equal("", environment["KEEP"].Value);
        Assert.Null(environment["REMOVE"].Value);
        Assert.Null(environment["HOST"].Value);
        Assert.Equal("explicit", environment["PASSED"].Value);
        Assert.Equal("fallback", environment["VALUE"].Value);
        Assert.Equal("last", environment["DUP"].Value);
    }

    [Fact]
    public async Task ServiceValuesNeverBecomeProjectInterpolationOrLeakAcrossServices()
    {
        var files = new MemoryFiles(new() { ["service"] = "CONTAINER_ONLY=private-value" });
        var result = await ComposeParser.ParseProjectAsync("""
            services:
              web:
                env_file: service
              db:
                environment: [CONTAINER_ONLY]
            """, Input(files));
        Assert.Null(result.Error);
        Assert.Equal("private-value", result.Document!.Services["web"].ContainerEnvironment["CONTAINER_ONLY"].Value);
        Assert.Null(result.Document.Services["db"].ContainerEnvironment["CONTAINER_ONLY"].Value);
        result = await ComposeParser.ParseProjectAsync(
            "services: {web: {env_file: service, image: '${CONTAINER_ONLY}'}}", Input(files));
        Assert.Equal("UnsetVariable", result.Error?.Code);
        Assert.Null(result.Document);
        // YAML interpolation fails before any service file reads.
        Assert.Single(files.Reads);
    }

    [Theory]
    [InlineData("VALUE=unquoted # comment", "unquoted")]
    [InlineData("VALUE=unquoted#literal", "unquoted#literal")]
    [InlineData("VALUE= # comment", "")]
    [InlineData("VALUE='${MISSING} # literal'", "${MISSING} # literal")]
    [InlineData("VALUE='it\\'s\\\\literal'", "it's\\\\literal")]
    [InlineData("VALUE=\"a\\nb\\rc\\td\\\\e\\\"f\"", "a\nb\rc\td\\e\"f")]
    [InlineData("VALUE=\"\\$MISSING $$MISSING\"", "$MISSING $MISSING")]
    [InlineData("export VALUE = \"${MISSING:-fallback}\" # comment", "fallback")]
    [InlineData("VALUE=${MISSING-default}", "default")]
    [InlineData("VALUE=${EMPTY-default}", "")]
    [InlineData("VALUE=${EMPTY:-default}", "default")]
    [InlineData("VALUE=${SET+alternate}", "alternate")]
    [InlineData("VALUE=${SET:+alternate}", "alternate")]
    [InlineData("VALUE=${EMPTY?private-message}", "")]
    [InlineData("VALUE=${SET:?private-message}", "set")]
    public async Task EnvironmentFileQuotingAndInterpolation(string text, string expected)
    {
        var result = await ComposeParser.ParseProjectAsync("services: {web: {env_file: service}}",
            Input(new MemoryFiles(new() { ["service"] = text }), [], new() { ["EMPTY"] = "", ["SET"] = "set" }));
        Assert.Null(result.Error);
        Assert.Equal(expected, result.Document!.Services["web"].ContainerEnvironment["VALUE"].Value);
    }

    [Fact]
    public async Task EarlierFileEntriesAreAvailableWithoutRescanningExpandedValues()
    {
        var result = await ComposeParser.ParseProjectAsync("services: {web: {image: '$FINAL'}}",
            Input(new MemoryFiles(new() { ["project"] = "FIRST=one\nSECOND=$FIRST\nFIRST=two\nFINAL=$FIRST-$SECOND-$SUPPLIED" }),
                ["project"], new() { ["SUPPLIED"] = "${NOT_RESCANNED}" }));
        Assert.Null(result.Error);
        Assert.Equal("two-one-${NOT_RESCANNED}", result.Document!.Services["web"].Image);
    }

    [Fact]
    public async Task MultilineSingleQuotedAndRawEnvironmentFilesPreserveTheirSpecifiedValues()
    {
        var files = new MemoryFiles(new()
        {
            ["multiline"] = "MULTI='first\nsecond\nthird'\nAFTER=$MULTI",
            ["raw"] = "QUOTED='literal'\nDOLLAR=${MISSING}\nHASH=value # retained"
        });
        var result = await ComposeParser.ParseProjectAsync(
            "services: {web: {env_file: [multiline, {path: raw, format: raw}]}}", Input(files));
        Assert.Null(result.Error);
        var environment = result.Document!.Services["web"].ContainerEnvironment;
        Assert.Equal("first\nsecond\nthird", environment["MULTI"].Value);
        Assert.Equal("first\nsecond\nthird", environment["AFTER"].Value);
        Assert.Equal("'literal'", environment["QUOTED"].Value);
        Assert.Equal("${MISSING}", environment["DOLLAR"].Value);
        Assert.Equal("value # retained", environment["HASH"].Value);
        Assert.Equal("services[0].env_file[1]", environment["DOLLAR"].Location.Source);
    }

    [Theory]
    [InlineData("../private-value", "UnsafeEnvironmentFilePath")]
    [InlineData("dir/../../private-value", "UnsafeEnvironmentFilePath")]
    [InlineData("/private-value", "UnsafeEnvironmentFilePath")]
    [InlineData("C:\\private-value", "UnsafeEnvironmentFilePath")]
    [InlineData("C:private-value", "UnsafeEnvironmentFilePath")]
    [InlineData("\\\\server\\private-value", "UnsafeEnvironmentFilePath")]
    [InlineData("\\\\?\\C:\\private-value", "UnsafeEnvironmentFilePath")]
    [InlineData("\\\\.\\pipe\\private-value", "UnsafeEnvironmentFilePath")]
    [InlineData("file:private-value", "UnsafeEnvironmentFilePath")]
    [InlineData("NUL", "UnsafeEnvironmentFilePath")]
    [InlineData("CONIN$", "UnsafeEnvironmentFilePath")]
    [InlineData("CONOUT$.txt", "UnsafeEnvironmentFilePath")]
    [InlineData("NUL .txt", "UnsafeEnvironmentFilePath")]
    [InlineData("dir/COM1.txt", "UnsafeEnvironmentFilePath")]
    [InlineData("dir/LPT¹", "UnsafeEnvironmentFilePath")]
    [InlineData("dir./file", "UnsafeEnvironmentFilePath")]
    [InlineData("dir /file", "UnsafeEnvironmentFilePath")]
    [InlineData("dir//file", "UnsafeEnvironmentFilePath")]
    [InlineData("dir/.", "UnsafeEnvironmentFilePath")]
    [InlineData("wild*card", "UnsafeEnvironmentFilePath")]
    public async Task UnsafePathsFailBeforeFileAccessAndAreNotEchoed(string path, string code)
    {
        var files = new MemoryFiles(new());
        var result = await ComposeParser.ParseProjectAsync("services: {web: {env_file: '$PATH_INPUT'}}",
            Input(files, [], new() { ["PATH_INPUT"] = path }));
        Assert.Null(result.Document);
        Assert.Equal(code, result.Error?.Code);
        Assert.Empty(files.Reads);
        Assert.DoesNotContain(path, result.Error!.ToString(), StringComparison.Ordinal);
        Assert.Equal("services[0].env_file[0]", result.Error.Source);
    }

    [Theory]
    [InlineData("VALUE=${MISSING:?private-message}", "RequiredVariable", 7)]
    [InlineData("VALUE=${MISSING}", "UnsetVariable", 7)]
    [InlineData("VALUE=${MISSING:-${OTHER}}", "UnsetVariable", 7)]
    [InlineData("VALUE=${SET/private-value/replacement}", "UnsupportedInterpolation", 7)]
    [InlineData("VALUE=\"private-value", "UnsupportedMultilineEnvironmentValue", 7)]
    [InlineData("VALUE=\"private-value\\q\"", "UnsupportedEnvironmentEscape", 7)]
    [InlineData("VALUE='private-value' garbage", "InvalidEnvironmentFile", 7)]
    [InlineData("9PRIVATE=value", "InvalidEnvironmentFile", 1)]
    [InlineData("VALUE=private-value\0", "InvalidEnvironmentFile", 20)]
    public async Task EnvironmentErrorsHaveSourceLocationsAndRedactedContent(string text, string code, long column)
    {
        var result = await ComposeParser.ParseProjectAsync("services: {}",
            Input(new MemoryFiles(new() { ["project"] = "# comment\r\n" + text }), ["project"]));
        Assert.Null(result.Document);
        Assert.Equal(new ComposeDiagnostic(code, 2, column) { Source = "project.env_file[0]" }, result.Error);
        Assert.DoesNotContain("private", result.Error!.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("env_file: {path: service, format: raw}", "EnvironmentFileMissing")]
    [InlineData("env_file: {path: service, format: json}", "UnsupportedEnvironmentFileFormat")]
    [InlineData("env_file: {required: false}", "ExpectedEnvironmentFilePath")]
    [InlineData("env_file: {path: service, required: maybe}", "ExpectedBoolean")]
    [InlineData("environment: {VALUE: []}", "ExpectedEnvironmentValue")]
    [InlineData("environment: [9VALUE=private-value]", "InvalidEnvironmentName")]
    [InlineData("environment: private-value", "ExpectedEnvironmentMappingOrList")]
    public async Task UnsupportedServiceShapesFailExplicitly(string field, string code)
    {
        var result = await ComposeParser.ParseProjectAsync("services: {web: {" + field + "}}", Input(new MemoryFiles(new())));
        Assert.Null(result.Document);
        Assert.Equal(code, result.Error?.Code);
        Assert.DoesNotContain("private-value", result.Error!.ToString(), StringComparison.Ordinal);
        Assert.Equal(code == "EnvironmentFileMissing" ? "services[0].env_file[0]" : "compose.yaml",
            result.Error.Source);
    }

    [Fact]
    public async Task NoImplicitEnvironmentFilesOrProcessVariablesAreImported()
    {
        var files = new MemoryFiles(new() { [".env"] = "VALUE=private-value" });
        var result = await ComposeParser.ParseProjectAsync(
            "services: {web: {image: '${USERNAME-default}'}}", Input(files));
        Assert.Equal("default", result.Document!.Services["web"].Image);
        Assert.Empty(files.Reads);
        result = await ComposeParser.ParseProjectAsync("services: {web: {image: '$VALUE'}}", Input(files));
        Assert.Equal("UnsetVariable", result.Error?.Code);
        Assert.Empty(files.Reads);
        result = await ComposeParser.ParseProjectAsync("services: {web: {image: '$VALUE'}}", Input(files, [".env"]));
        Assert.Equal("private-value", result.Document!.Services["web"].Image);
        Assert.Equal(".env", Assert.Single(files.Reads));
    }

    [Fact]
    public async Task FileFailuresAreSanitizedAndNeverReturnPartialDocuments()
    {
        foreach (var failure in Enum.GetValues<ComposeFileFailure>())
        {
            var files = new MemoryFiles(new()) { Failure = failure };
            var result = await ComposeParser.ParseProjectAsync(
                "services: {web: {env_file: service}}", Input(files));
            Assert.Null(result.Document);
            Assert.Equal(failure switch
            {
                ComposeFileFailure.Missing => "EnvironmentFileMissing",
                ComposeFileFailure.Unsafe => "UnsafeEnvironmentFilePath",
                ComposeFileFailure.TooLarge => "EnvironmentFilesTooLarge",
                _ => "EnvironmentFileUnreadable"
            }, result.Error?.Code);
        }
        var thrown = await ComposeParser.ParseProjectAsync(
            "services: {web: {env_file: service}}", Input(new ThrowingFiles()));
        Assert.Equal("EnvironmentFileUnreadable", thrown.Error?.Code);
        Assert.DoesNotContain("private-value", thrown.Error!.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task FileAndExpansionBudgetsAreBounded()
    {
        var many = await ComposeParser.ParseProjectAsync("services: {}",
            Input(new MemoryFiles(new() { ["file"] = "" }), Enumerable.Repeat("file", 33).ToArray()));
        Assert.Equal("TooManyEnvironmentFiles", many.Error?.Code);
        var large = await ComposeParser.ParseProjectAsync("services: {}",
            Input(new MemoryFiles(new() { ["file"] = new('x', 1_048_577) }), ["file"]));
        Assert.Equal("EnvironmentFilesTooLarge", large.Error?.Code);
        var expansion = await ComposeParser.ParseProjectAsync("services: {}",
            Input(new MemoryFiles(new() { ["file"] = "VALUE=$BIG$BIG" }), ["file"], new() { ["BIG"] = new('x', 600_000) }));
        Assert.Equal("InterpolationTooLarge", expansion.Error?.Code);
        Assert.Null(expansion.Document);
    }

    [Fact]
    public async Task ExplicitRootAndCancellationAreRequired()
    {
        var files = new MemoryFiles(new());
        foreach (var root in new[] { "", "relative", @"\\server\share", @"\\?\C:\root" })
        {
            var result = await ComposeParser.ParseProjectAsync("services: {}", Input(files) with { ProjectRoot = root });
            Assert.Equal("UnsafeProjectRoot", result.Error?.Code);
        }
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            ComposeParser.ParseProjectAsync("services: {}", Input(files), cancellation.Token));
        Assert.Empty(files.Reads);
    }

    [Fact]
    public async Task PhysicalReaderOnlyReadsSyntheticRootedFilesAndEnforcesLimits()
    {
        var root = Path.Combine(Path.GetTempPath(), "compose-fixture-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            await File.WriteAllTextAsync(Path.Combine(root, "synthetic-input"), "VALUE=synthetic");
            var reader = new ComposeFileAccess();
            var result = await ComposeParser.ParseProjectAsync(
                "services: {web: {image: '$VALUE', env_file: './synthetic-input'}}",
                new(root, reader) { EnvironmentFiles = ["synthetic-input"] });
            Assert.Null(result.Error);
            Assert.Equal("synthetic", result.Document!.Services["web"].Image);
            Assert.Equal("synthetic", result.Document.Services["web"].ContainerEnvironment["VALUE"].Value);
            Assert.Equal(ComposeFileFailure.TooLarge,
                (await reader.ReadTextAsync(root, "synthetic-input", 1, TestContextToken)).Failure);
            Assert.Equal(ComposeFileFailure.Missing,
                (await reader.ReadTextAsync(root, "missing", 100, TestContextToken)).Failure);
            Assert.Equal(ComposeFileFailure.Unsafe,
                (await reader.ReadTextAsync(root, "../escape", 100, TestContextToken)).Failure);
            // Directory reparse points are exercised with an in-root junction on Windows, without symlink privileges.
            if (OperatingSystem.IsWindows())
            {
                var link = Path.Combine(root, "linked");
                var target = Path.Combine(root, "target");
                Directory.CreateDirectory(target);
                var process = new System.Diagnostics.ProcessStartInfo("cmd.exe") { UseShellExecute = false, CreateNoWindow = true };
                process.ArgumentList.Add("/c");
                process.ArgumentList.Add("mklink");
                process.ArgumentList.Add("/J");
                process.ArgumentList.Add(link);
                process.ArgumentList.Add(target);
                using var child = System.Diagnostics.Process.Start(process)!;
                await child.WaitForExitAsync();
                Assert.Equal(0, child.ExitCode);
                try
                {
                    Assert.Equal(ComposeFileFailure.Unsafe,
                        (await reader.ReadTextAsync(root, "linked/missing", 100, TestContextToken)).Failure);
                    Assert.Equal(ComposeFileFailure.Unsafe,
                        (await reader.ReadTextAsync(link, "missing", 100, TestContextToken)).Failure);
                }
                finally { Directory.Delete(link); }
            }
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    private static CancellationToken TestContextToken => CancellationToken.None;

    private static ComposeProjectInput Input(IComposeFileAccess files, string[]? paths = null,
        Dictionary<string, string?>? variables = null) =>
        new(Path.GetFullPath(Directory.GetCurrentDirectory()), files)
        {
            EnvironmentFiles = paths ?? [],
            Variables = variables ?? new()
        };

    private sealed class MemoryFiles(Dictionary<string, string> contents) : IComposeFileAccess
    {
        public List<string> Reads { get; } = [];
        public ComposeFileFailure? Failure { get; init; }

        public Task<ComposeFileReadResult> ReadTextAsync(string projectRoot, string relativePath,
            int characterLimit, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Assert.True(Path.IsPathFullyQualified(projectRoot));
            Reads.Add(relativePath);
            return Task.FromResult(Failure is { } failure ? new(null, failure) :
                contents.TryGetValue(relativePath, out var text) ? new ComposeFileReadResult(text) :
                new(null, ComposeFileFailure.Missing));
        }
    }

    private sealed class ThrowingFiles : IComposeFileAccess
    {
        public Task<ComposeFileReadResult> ReadTextAsync(string projectRoot, string relativePath,
            int characterLimit, CancellationToken cancellationToken) =>
            throw new IOException("private-value");
    }
}
