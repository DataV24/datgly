using Datgly.Core;
using Datgly.Core.Lockfiles;

namespace Datgly.Tests;

/// <summary>Versions from JavaScript, Python, Rust and PHP lock files, and keys for names found in two ecosystems.</summary>
public class LockfileTests
{
    private static MeasuredEnvironment Read(TempProject p) => ProjectEnvironment.Read(p.Root);

    private static AttemptLogger Logger(AttemptStore store) => new(store, _ => new SourceInfo(null, "Ana"), "C:/nohome");

    // ---------- JavaScript ----------

    [Fact]
    public void PackageLock_V1_ReadsNestedDependencies()
    {
        using var p = new TempProject();
        p.Write("package-lock.json", """
            {
              "name": "app", "version": "1.0.0", "lockfileVersion": 1,
              "dependencies": {
                "react": { "version": "16.14.0", "dependencies": { "loose-envify": { "version": "1.4.0" } } },
                "loose-envify": { "version": "1.3.1" },
                "local-lib": { "version": "file:../local-lib" }
              }
            }
            """);

        var env = Read(p);

        Assert.Equal("16.14.0", env["react"]);
        Assert.Equal("1.3.1 | 1.4.0", env["loose-envify"]);
        Assert.False(env.ContainsKey("local-lib"));
        Assert.False(env.ContainsKey("app"));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void PackageLock_V2AndV3_ReadPackagesByPath_SkippingTheRootAndWorkspaces(int lockfileVersion)
    {
        using var p = new TempProject();
        p.Write("package-lock.json", $$"""
            {
              "name": "app", "version": "1.0.0", "lockfileVersion": {{lockfileVersion}},
              "packages": {
                "": { "name": "app", "version": "1.0.0" },
                "packages/ui": { "name": "ui", "version": "0.1.0" },
                "node_modules/ui": { "resolved": "packages/ui", "link": true },
                "node_modules/react": { "version": "18.2.0" },
                "node_modules/@types/node": { "version": "20.11.5" },
                "node_modules/a/node_modules/react": { "version": "17.0.2" }
              },
              "dependencies": { "react": { "version": "1.0.0" } }
            }
            """);

        var env = Read(p);

        Assert.Equal("17.0.2 | 18.2.0", env["react"]);
        Assert.Equal("20.11.5", env["@types/node"]);
        Assert.False(env.ContainsKey("ui"));
        Assert.False(env.ContainsKey("app"));
        Assert.Equal(Ecosystem.Npm, env.Origins["react"]);
    }

    [Fact]
    public void PnpmLock_V5()
    {
        using var p = new TempProject();
        p.Write("pnpm-lock.yaml", """
            lockfileVersion: 5.4

            specifiers:
              react: ^18.2.0

            dependencies:
              react: 18.2.0

            packages:

              /@babel/core/7.22.0:
                resolution: {integrity: sha512-x}
                dev: true

              /react-dom/18.2.0_react@18.2.0:
                resolution: {integrity: sha512-y}
                peerDependencies:
                  react: ^18.2.0

              /react/18.2.0:
                resolution: {integrity: sha512-z}

              registry.npmjs.org/odd/-/odd-1.0.0.tgz:
                resolution: {tarball: x}
            """);

        var env = Read(p);

        Assert.Equal("7.22.0", env["@babel/core"]);
        Assert.Equal("18.2.0", env["react-dom"]);
        Assert.Equal("18.2.0", env["react"]);
        Assert.DoesNotContain(env.Keys, k => k.Contains("odd"));
    }

    [Fact]
    public void PnpmLock_V6()
    {
        using var p = new TempProject();
        p.Write("pnpm-lock.yaml", """
            lockfileVersion: '6.0'

            dependencies:
              react-dom:
                specifier: ^18.2.0
                version: 18.2.0(react@18.2.0)

            packages:

              /@babel/core@7.23.0:
                resolution: {integrity: sha512-x}

              /react-dom@18.2.0(react@18.2.0):
                resolution: {integrity: sha512-y}

              /react@18.2.0:
                resolution: {integrity: sha512-z}
            """);

        var env = Read(p);

        Assert.Equal("7.23.0", env["@babel/core"]);
        Assert.Equal("18.2.0", env["react-dom"]);
        Assert.Equal("18.2.0", env["react"]);
    }

    [Fact]
    public void PnpmLock_V9_ReadsPackagesNotSnapshots()
    {
        using var p = new TempProject();
        p.Write("pnpm-lock.yaml", """
            lockfileVersion: '9.0'

            importers:

              .:
                dependencies:
                  react:
                    specifier: ^18.3.1
                    version: 18.3.1

            packages:

              '@babel/core@7.24.0':
                resolution: {integrity: sha512-x}

              react@18.3.1:
                resolution: {integrity: sha512-z}

              react@17.0.2:
                resolution: {integrity: sha512-w}

            snapshots:

              not-a-package@9.9.9:
                dependencies: {}
            """);

        var env = Read(p);

        Assert.Equal("7.24.0", env["@babel/core"]);
        Assert.Equal("17.0.2 | 18.3.1", env["react"]);
        Assert.False(env.ContainsKey("not-a-package"));
    }

    [Fact]
    public void YarnLock_Classic()
    {
        using var p = new TempProject();
        p.Write("yarn.lock", """
            # THIS IS AN AUTOGENERATED FILE. DO NOT EDIT THIS FILE DIRECTLY.
            # yarn lockfile v1


            "@babel/code-frame@^7.0.0", "@babel/code-frame@^7.10.4":
              version "7.12.13"
              resolved "https://registry.yarnpkg.com/@babel/code-frame/-/code-frame-7.12.13.tgz#abc"
              dependencies:
                "@babel/highlight" "^7.12.13"

            lodash@^4.17.21:
              version "4.17.21"
              resolved "https://registry.yarnpkg.com/lodash/-/lodash-4.17.21.tgz#def"

            lodash@^3.0.0:
              version "3.10.1"
            """);

        var env = Read(p);

        Assert.Equal("7.12.13", env["@babel/code-frame"]);
        Assert.Equal("3.10.1 | 4.17.21", env["lodash"]);
        Assert.False(env.ContainsKey("@babel/highlight"));
    }

    [Fact]
    public void YarnLock_Berry_SkipsMetadataAndWorkspaces()
    {
        using var p = new TempProject();
        p.Write("yarn.lock", """
            # This file is generated by running "yarn install" inside your project.

            __metadata:
              version: 6
              cacheKey: 8

            "@babel/core@npm:^7.0.0, @babel/core@npm:^7.12.3":
              version: 7.22.0
              resolution: "@babel/core@npm:7.22.0"
              languageName: node
              linkType: hard

            "my-app@workspace:.":
              version: 0.0.0-use.local
              resolution: "my-app@workspace:."

            "resolve@patch:resolve@npm%3A^1.20.0#~builtin<compat/resolve>":
              version: 1.22.8
              resolution: "resolve@patch:resolve@npm%3A1.22.8#~builtin<compat/resolve>::version=1.22.8&hash=c3c19d"
            """);

        var env = Read(p);

        Assert.Equal("7.22.0", env["@babel/core"]);
        Assert.Equal("1.22.8", env["resolve"]);
        Assert.False(env.ContainsKey("my-app"));
        Assert.False(env.ContainsKey("__metadata"));
    }

    [Fact]
    public void PackageJsonAlone_IsNotMeasured()
    {
        using var p = new TempProject();
        p.Write("package.json", """{ "dependencies": { "react": "^18.2.0" } }""");
        p.Write("pyproject.toml", "[project]\ndependencies = [\"requests>=2\"]\n");

        var env = Read(p);

        Assert.False(env.ContainsKey("react"));
        Assert.False(env.ContainsKey("requests"));
    }

    // ---------- Python ----------

    [Fact]
    public void UvLock_SkipsTheEditableProject_AndNormalizesNames()
    {
        using var p = new TempProject();
        p.Write("uv.lock", """
            version = 1
            requires-python = ">=3.12"

            [[package]]
            name = "certifi"
            version = "2024.2.2"
            source = { registry = "https://pypi.org/simple" }
            sdist = { url = "https://x/certifi.tar.gz", hash = "sha256:a" }
            wheels = [
                { url = "https://x/certifi.whl", hash = "sha256:b" },
            ]

            [[package]]
            name = "my-app"
            version = "0.1.0"
            source = { editable = "." }
            dependencies = [
                { name = "requests" },
            ]

            [package.metadata]
            requires-dist = [{ name = "requests", specifier = ">=2" }]

            [[package]]
            name = "Typing_Extensions"
            version = "4.10.0"
            source = { registry = "https://pypi.org/simple" }
            """);

        var env = Read(p);

        Assert.Equal("2024.2.2", env["certifi"]);
        Assert.Equal("4.10.0", env["typing-extensions"]);
        Assert.False(env.ContainsKey("my-app"));
        Assert.False(env.ContainsKey("requests"));
    }

    [Fact]
    public void PoetryLock()
    {
        using var p = new TempProject();
        p.Write("poetry.lock", """
            # This file is automatically @generated by Poetry 1.8.2 and should not be changed by hand.

            [[package]]
            name = "django"
            version = "5.0.3"
            description = "A high-level Python web framework."
            optional = false
            python-versions = ">=3.10"
            files = [
                {file = "Django-5.0.3-py3-none-any.whl", hash = "sha256:x"},
            ]

            [package.dependencies]
            asgiref = ">=3.7.0,<4"

            [package.extras]
            argon2 = ["argon2-cffi (>=19.1.0)"]

            [[package]]
            name = "zope.interface"
            version = "6.2"
            description = "Interfaces for Python"
            optional = false
            python-versions = ">=3.7"
            files = []

            [package.source]
            type = "legacy"
            url = "https://example.org/simple"
            reference = "mirror"

            [metadata]
            lock-version = "2.0"
            python-versions = "^3.12"
            content-hash = "abc"
            """);

        var env = Read(p);

        Assert.Equal("5.0.3", env["django"]);
        Assert.Equal("6.2", env["zope-interface"]);
        Assert.False(env.ContainsKey("asgiref"));
    }

    [Fact]
    public void PipfileLock_ReadsDefaultAndDevelop()
    {
        using var p = new TempProject();
        p.Write("Pipfile.lock", """
            {
              "_meta": { "hash": { "sha256": "x" }, "pipfile-spec": 6 },
              "default": {
                "Flask": { "hashes": ["sha256:a"], "version": "==3.0.2" },
                "git-thing": { "git": "https://example.org/x.git", "ref": "abc" }
              },
              "develop": {
                "pytest": { "version": "==8.1.1", "markers": "python_version >= '3.8'" }
              }
            }
            """);

        var env = Read(p);

        Assert.Equal("3.0.2", env["flask"]);
        Assert.Equal("8.1.1", env["pytest"]);
        Assert.False(env.ContainsKey("git-thing"));
    }

    [Fact]
    public void Requirements_OnlyPinnedLines_InEveryRequirementsFile()
    {
        using var p = new TempProject();
        p.Write("requirements.txt", """
            # Comment
            -r requirements-base.txt
            --index-url https://example.org/simple
            Django==5.0.3  # the web framework
            requests[security,socks]==2.31.0 ; python_version >= "3.8"
            numpy>=1.26
            pandas~=2.2
            celery==5.*
            urllib3 == 2.2.1 \
                --hash=sha256:abc
            mypkg @ https://example.org/mypkg.whl
            -e git+https://example.org/x.git#egg=x
            """);
        p.Write("requirements-dev.txt", "Ruamel.Yaml==0.18.6\n");
        p.Write("constraints.txt", "black==24.2.0\n");

        var env = Read(p);

        Assert.Equal("5.0.3", env["django"]);
        Assert.Equal("2.31.0", env["requests"]);
        Assert.Equal("2.2.1", env["urllib3"]);
        Assert.Equal("0.18.6", env["ruamel-yaml"]);
        Assert.False(env.ContainsKey("numpy"));
        Assert.False(env.ContainsKey("pandas"));
        Assert.False(env.ContainsKey("celery"));
        Assert.False(env.ContainsKey("mypkg"));
        Assert.False(env.ContainsKey("black"));
    }

    [Fact]
    public void Logger_AcceptsAnyPep503Spelling_OfAPythonName()
    {
        using var p = new TempProject();
        p.Write("requirements.txt", "Django-Rest-Framework==3.15.1\n");
        var store = new AttemptStore(p.Root, TextWriter.Null);

        Logger(store).Log(new LogRequest("Serializers", "Upgrade DRF", "failed", "Breaks nested writes", ["django_rest.framework"]));

        Assert.Equal("3.15.1", store.LoadAll().Single().Conditions["django-rest-framework"]);
    }

    // ---------- Rust and PHP ----------

    [Fact]
    public void CargoLock_KeepsBothVersionsOfACrate_AndSkipsLocalCrates()
    {
        using var p = new TempProject();
        p.Write("Cargo.lock", """
            # This file is automatically @generated by Cargo.
            # It is not intended for manual editing.
            version = 3

            [[package]]
            name = "my-app"
            version = "0.1.0"
            dependencies = [
             "serde",
             "syn 1.0.109",
             "syn 2.0.52",
            ]

            [[package]]
            name = "serde"
            version = "1.0.197"
            source = "registry+https://github.com/rust-lang/crates.io-index"
            checksum = "abc"

            [[package]]
            name = "syn"
            version = "1.0.109"
            source = "registry+https://github.com/rust-lang/crates.io-index"

            [[package]]
            name = "syn"
            version = "2.0.52"
            source = "registry+https://github.com/rust-lang/crates.io-index"
            """);

        var env = Read(p);

        Assert.Equal("1.0.197", env["serde"]);
        Assert.Equal("1.0.109 | 2.0.52", env["syn"]);
        Assert.False(env.ContainsKey("my-app"));
    }

    [Fact]
    public void ComposerLock_ReadsPackagesAndPackagesDev()
    {
        using var p = new TempProject();
        p.Write("composer.lock", """
            {
              "_readme": ["This file locks the dependencies of your project to a known state"],
              "content-hash": "x",
              "packages": [
                { "name": "laravel/framework", "version": "v11.0.7", "source": { "type": "git" } },
                { "name": "monolog/monolog", "version": "3.5.0" }
              ],
              "packages-dev": [
                { "name": "phpunit/phpunit", "version": "11.0.6" }
              ],
              "platform": { "php": "^8.2" }
            }
            """);

        var env = Read(p);

        Assert.Equal("v11.0.7", env["laravel/framework"]);
        Assert.Equal("3.5.0", env["monolog/monolog"]);
        Assert.Equal("11.0.6", env["phpunit/phpunit"]);
    }

    // ---------- Language versions ----------

    [Fact]
    public void LanguageVersions_ComeFromProjectFiles_WithoutRunningCommands()
    {
        using var p = new TempProject();
        p.Write(".nvmrc", "v20.11.0\n");
        p.Write(".python-version", "# pyenv\n3.12.2\n");
        p.Write("rust-toolchain.toml", "[toolchain]\nchannel = \"1.76.0\"\ncomponents = [\"clippy\"]\n");
        var called = new List<string>();

        var env = ProjectEnvironment.Read(p.Root, ProjectEnvironment.LanguageKeys.ToArray(), (key, _) => { lock (called) called.Add(key); return "9.9.9"; });

        Assert.Equal("20.11.0", env["@node"]);
        Assert.Equal("3.12.2", env["@python"]);
        Assert.Equal("1.76.0", env["@rust"]);
        // php has no project file, and dotnet has no global.json here: only those run.
        Assert.Equal(["@sdk", "@php"], called.Order().Reverse());
        Assert.Equal("9.9.9", env["@php"]);
    }

    [Fact]
    public void LanguageVersions_OtherFileNames()
    {
        using var p = new TempProject();
        p.Write(".node-version", "18.19.1");
        p.Write("rust-toolchain", "1.70.0\n");

        var env = ProjectEnvironment.Read(p.Root, [], (_, _) => throw new InvalidOperationException("must not run"));

        Assert.Equal("18.19.1", env["@node"]);
        Assert.Equal("1.70.0", env["@rust"]);
        Assert.False(env.ContainsKey("@python"));
        Assert.False(env.ContainsKey("@php"));
    }

    [Fact]
    public void LanguageCommands_RunOnlyForNamedKeys_AndAFailureLeavesTheKeyOut()
    {
        using var p = new TempProject();
        var called = new List<string>();
        string? Fake(string key, string root) { lock (called) called.Add(key); return key == "@node" ? "20.1.0" : null; }

        var env = ProjectEnvironment.Read(p.Root, ProjectEnvironment.NamedLanguages(["react", "@NODE", "@python"]), Fake);

        // The commands run at the same time, so they can start in any order.
        Assert.Equal(["@node", "@python"], called.Order(StringComparer.Ordinal));
        Assert.Equal("20.1.0", env["@node"]);
        Assert.False(env.ContainsKey("@python"));
        Assert.False(env.ContainsKey("@sdk"));
    }

    [Theory]
    [InlineData("v20.11.0", "20.11.0")]
    [InlineData("Python 3.12.1", "3.12.1")]
    [InlineData("rustc 1.83.0 (90b35a623 2024-11-26)", "1.83.0")]
    [InlineData("PHP 8.3.1 (cli) (built: Dec 20 2023 14:22:11) (NTS Visual C++ 2019 x64)", "8.3.1")]
    [InlineData("10.0.100", "10.0.100")]
    [InlineData("Python 3.13.0rc1", "3.13.0")]
    [InlineData("no version here", null)]
    public void ParseVersion_FindsTheNumber(string output, string? expected) =>
        Assert.Equal(expected, ProjectEnvironment.ParseVersion(output));

    // ---------- Mixed projects and names in two ecosystems ----------

    [Fact]
    public void MixedProject_JavaScriptAndPython()
    {
        using var p = new TempProject();
        p.Write("web/package-lock.json", """{ "lockfileVersion": 3, "packages": { "node_modules/vite": { "version": "5.1.6" } } }""");
        p.Write("api/uv.lock", "[[package]]\nname = \"fastapi\"\nversion = \"0.110.0\"\nsource = { registry = \"https://pypi.org/simple\" }\n");

        var env = Read(p);

        Assert.Equal("5.1.6", env["vite"]);
        Assert.Equal("0.110.0", env["fastapi"]);
        Assert.Equal(Ecosystem.Npm, env.Origins["vite"]);
        Assert.Equal(Ecosystem.PyPI, env.Origins["fastapi"]);
    }

    private static TempProject ClashProject()
    {
        var p = new TempProject();
        p.Write("web/package-lock.json", """
            { "lockfileVersion": 3, "packages": {
                "node_modules/requests": { "version": "0.3.0" },
                "node_modules/react": { "version": "18.2.0" },
                "node_modules/@types/node": { "version": "20.11.5" } } }
            """);
        p.Write("api/requirements.txt", "requests==2.31.0\n");
        return p;
    }

    [Fact]
    public void NameInTwoEcosystems_GetsPrefixedKeys_OthersStayPlain()
    {
        using var p = ClashProject();

        var env = Read(p);

        Assert.Equal("0.3.0", env["npm:requests"]);
        Assert.Equal("2.31.0", env["pypi:requests"]);
        Assert.False(env.ContainsKey("requests"));
        Assert.Equal("18.2.0", env["react"]);
    }

    [Fact]
    public void Logger_RejectsAnAmbiguousName_AndSuggestsThePrefixedKeys()
    {
        using var p = ClashProject();
        var store = new AttemptStore(p.Root, TextWriter.Null);

        var ex = Assert.Throws<AttemptValidationException>(() =>
            Logger(store).Log(new LogRequest("HTTP", "Retry on 429", "failed", "Rate limit stays", ["requests"])));

        Assert.Equal("condition 'requests' is in more than one ecosystem; use npm:requests or pypi:requests.", ex.Message);
        Assert.Empty(store.LoadAll());
    }

    [Fact]
    public void Logger_AcceptsPrefixedKeys_AndAPrefixOnAUniqueName()
    {
        using var p = ClashProject();
        var store = new AttemptStore(p.Root, TextWriter.Null);

        Logger(store).Log(new LogRequest("HTTP", "Retry on 429", "failed", "Rate limit stays", ["pypi:Requests", "npm:react", "npm:@types/node"]));
        var conditions = store.LoadAll().Single().Conditions;

        Assert.Equal("2.31.0", conditions["pypi:requests"]);
        Assert.Equal("18.2.0", conditions["react"]);
        Assert.Equal("20.11.5", conditions["@types/node"]);
        Assert.Throws<AttemptValidationException>(() =>
            Logger(store).Log(new LogRequest("HTTP", "Other", "failed", "x", ["pypi:react"])));
    }

    [Fact]
    public void OldRecordWithAPlainKey_ThatNowClashes_IsComparedWithNuget()
    {
        using var p = new TempProject();
        p.Write("App/App.csproj", TempProject.Csproj(("Shared", "1.0.0")));
        var store = new AttemptStore(p.Root, TextWriter.Null);
        Logger(store).Log(new LogRequest("Startup", "Use Shared helpers", "failed", "Throws on start", ["Shared"]));

        p.Write("web/package-lock.json", """{ "lockfileVersion": 3, "packages": { "node_modules/shared": { "version": "9.9.9" } } }""");
        Assert.Contains("| VALID |", new AttemptSearch(store).Find("use shared helpers startup", null));

        p.Write("App/App.csproj", TempProject.Csproj(("Shared", "2.0.0")));
        Assert.Contains("CHANGED (Shared 1.0.0->2.0.0)", new AttemptSearch(store).Find("use shared helpers startup", null));
    }

    // ---------- Ignored folders ----------

    [Fact]
    public void IgnoredFolders_AreNotRead()
    {
        using var p = new TempProject();
        var lockJson = """{ "lockfileVersion": 3, "packages": { "node_modules/hidden": { "version": "1.0.0" } } }""";
        foreach (var dir in (string[])["node_modules/x", ".venv", "venv", "vendor/x", "target", "bin", "obj", ".git", ".dart_tool", ".attempts"])
        {
            p.Write($"{dir}/package-lock.json", lockJson);
            p.Write($"{dir}/requirements.txt", "hiddenpy==1.0.0\n");
            p.Write($"{dir}/Cargo.lock", "[[package]]\nname = \"hiddenrs\"\nversion = \"1.0.0\"\nsource = \"registry+x\"\n");
            p.Write($"{dir}/composer.lock", """{ "packages": [ { "name": "hidden/php", "version": "1.0.0" } ] }""");
        }
        p.Write("src/requirements.txt", "visible==1.0.0\n");

        var env = Read(p);

        Assert.Equal("1.0.0", env["visible"]);
        Assert.DoesNotContain(env.Keys, k => k.Contains("hidden"));
    }

    [Fact]
    public void ABrokenLockFile_IsSkippedWithAWarning()
    {
        using var p = new TempProject();
        p.Write("package-lock.json", "{ not json");
        p.Write("requirements.txt", "ok==1.0\n");

        var env = Read(p);

        Assert.Equal("1.0", env["ok"]);
    }

    // ---------- Speed ----------

    [Fact]
    public void Hook_AnswersInUnderTwoSeconds_WithA5MbPackageLock_AndALargePnpmLock()
    {
        using var p = new TempProject();
        var npm = new System.Text.StringBuilder("""{ "name": "big", "lockfileVersion": 3, "requires": true, "packages": { "": { "name": "big" }""");
        for (var i = 0; npm.Length < 5 * 1024 * 1024; i++)
            npm.Append($$""", "node_modules/pkg-{{i}}": { "version": "1.{{i % 50}}.{{i % 7}}", "resolved": "https://registry.npmjs.org/pkg-{{i}}/-/pkg-{{i}}-1.0.0.tgz", "integrity": "sha512-{{new string('x', 88)}}", "dev": true }""");
        npm.Append(""", "node_modules/react": { "version": "18.2.0" } } }""");
        p.Write("web/package-lock.json", npm.ToString());
        Assert.True(new FileInfo(Path.Combine(p.Root, "web", "package-lock.json")).Length >= 5 * 1024 * 1024);

        var pnpm = new System.Text.StringBuilder("lockfileVersion: '9.0'\n\npackages:\n\n");
        for (var i = 0; i < 30_000; i++)
            pnpm.Append($"  '@scope/lib-{i}@2.{i % 40}.0':\n    resolution: {{integrity: sha512-{new string('y', 88)}}}\n    engines: {{node: '>=18'}}\n\n");
        pnpm.Append("snapshots:\n\n");
        for (var i = 0; i < 30_000; i++)
            pnpm.Append($"  '@scope/lib-{i}@2.{i % 40}.0':\n    dependencies:\n      react: 18.2.0\n\n");
        p.Write("app/pnpm-lock.yaml", pnpm.ToString());

        var store = new AttemptStore(p.Root, TextWriter.Null);
        Logger(store).Log(new LogRequest("Render list", "Use useId for keys", "failed", "Hydration mismatch in SSR", ["react", "@scope/lib-7"]));
        var hook = new AttemptHook(p.Root, TextWriter.Null, homePath: "C:/nohome");
        var prompt = System.Text.Json.Nodes.JsonNode.Parse("""{ "session_id": "s1", "hook_event_name": "UserPromptSubmit", "prompt": "render list with useId" }""")!.ToJsonString();

        var watch = System.Diagnostics.Stopwatch.StartNew();
        var answer = hook.Handle(prompt);
        watch.Stop();

        Assert.Contains("| VALID |", answer);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2), $"took {watch.Elapsed.TotalMilliseconds} ms");
    }

    // ---------- End to end ----------

    [Fact]
    public void EndToEnd_ReactCondition_IsValid_ThenChangedWhenTheLockChanges()
    {
        using var p = new TempProject();
        const string Lock = """{ "lockfileVersion": 3, "packages": { "node_modules/react": { "version": "VERSION" } } }""";
        p.Write("package-lock.json", Lock.Replace("VERSION", "18.2.0"));
        var store = new AttemptStore(p.Root, TextWriter.Null);

        Logger(store).Log(new LogRequest("Render list", "Use useId for keys", "failed", "Hydration mismatch in SSR", ["react"]));
        Assert.Equal("18.2.0", store.LoadAll().Single().Conditions["react"]);
        Assert.Contains("| VALID |", new AttemptSearch(store).Find("use useid render list", null));

        p.Write("package-lock.json", Lock.Replace("VERSION", "18.3.1"));
        Assert.Contains("CHANGED (react 18.2.0->18.3.1)", new AttemptSearch(store).Find("use useid render list", null));
    }
}
