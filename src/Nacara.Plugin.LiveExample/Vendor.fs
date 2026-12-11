namespace Nacara.Plugins

open System
open System.IO
open System.Net.Http
open System.Reflection
open System.Text.Json
open System.Text.RegularExpressions
open Nacara.Core
open Nacara.Plugins.Internal

/// <summary>Which build of the Fable compiler a site's snippets are compiled by.</summary>
/// <remarks>
/// <para>A pair: the packages declare no dependency on each other, but the compiler holds a list
/// of the assemblies it expects and the metadata package has to ship them.</para>
/// <para><c>Latest</c> asks npm at every build, so two builds of the same commit can differ. What
/// it picked is logged.</para>
/// </remarks>
type FableRelease =
    /// A pair that was released and tried together.
    | Pinned of standalone: string * metadata: string
    /// Whatever npm calls latest, asked for when the site is built.
    | Latest

/// <summary>Which Fable precompiles a library, and how it is started.</summary>
/// <remarks>
/// <para>A precompiled library is only readable by the Fable that wrote it, so the default fetches
/// the one the browser's compiler was built from rather than trusting whatever is installed.</para>
/// <para>A site that names its own is then the one keeping the two in step, and is told when they
/// have drifted.</para>
/// </remarks>
type FableCli =
    /// Fetched from NuGet by dnx, at the version the browser's compiler was built from.
    | FetchedFable of version: string
    /// A CLI the site named, and the version it ought to be.
    | NamedFable of tool: string * expected: string option

    /// <summary>What it is, for a log line.</summary>
    member this.Describe =
        match this with
        | FetchedFable version -> $"Fable %s{version}"
        | NamedFable(tool, _) -> tool

    /// <summary>What distinguishes one Fable's output from another's, for the cache.</summary>
    member this.Identity =
        match this with
        | FetchedFable version -> version
        | NamedFable(tool, expected) ->
            let expected = expected |> Option.defaultValue "unknown"
            $"%s{tool}@%s{expected}"

/// <summary>
/// The compiler a live snippet runs on, and where a site gets it.
/// </summary>
/// <remarks>
/// <para>Three npm packages, fetched once per machine by <see cref="T:Nacara.Core.Tool" /> and
/// copied into the site: the Fable compiler built for the browser, the assemblies it type-checks
/// against, and - when snippets colour with tree-sitter - the browser build of tree-sitter.</para>
/// <para>Emitted into the output rather than loaded from a CDN, so a site works offline and
/// behind a proxy.</para>
/// </remarks>
[<RequireQualifiedAccess>]
module Vendor =

    /// Pinned, so a site built today builds the same tomorrow.
    let StandaloneVersion = "4.0.0-beta.9"

    let MetadataVersion = "2.2.1"

    /// <summary>The pair this plugin was built and tried against.</summary>
    let Default = Pinned(StandaloneVersion, MetadataVersion)

    /// <summary>Where a site keeps all of this.</summary>
    let Directory = "assets/live-example"

    /// <summary>Where the highlighting plugin's browser files are, relative to this one's.</summary>
    /// <remarks>The two plugins emit side by side and the grammars are shared, so a site that
    /// colours its snippets and its blocks with tree-sitter ships one copy of each.</remarks>
    let TreeSitterPath =
        Path.GetRelativePath(Directory, Browser.Directory).Replace('\\', '/') + "/"

    /// <summary>Where a build of the compiler, its references and a precompiled library are served
    /// from, each relative to <see cref="P:Nacara.Plugins.LiveExample.Vendor.Directory" />.</summary>
    type Layout =
        {
            /// The compiler. Changes with fable-standalone and nothing else.
            Compiler: string
            /// What the checker reads. Changes with fable-metadata and nothing else.
            Refs: string
            /// The precompiled library: its JavaScript, its assembly and the assemblies it references.
            Precompiled: string
        }

    /// <summary>Where each of those goes, for these versions and this library.</summary>
    /// <param name="standalone">The version of fable-standalone in hand.</param>
    /// <param name="metadata">The version of fable-metadata in hand.</param>
    /// <param name="tag">What the precompiled library is, when there is one.</param>
    let layout (standalone: string) (metadata: string) (tag: string option) =
        {
            Compiler = $"compiler/%s{standalone}"
            Refs = $"refs/%s{metadata}"
            Precompiled =
                match tag with
                | Some tag -> $"precompiled/%s{tag}"
                | None -> "precompiled"
        }

    /// <summary>
    /// The suffix put on every assembly the type-checker downloads.
    /// </summary>
    /// <remarks>
    /// GitHub Pages compresses by content type and will not compress a <c>.dll</c> - 6.9 MB
    /// uncompressed to anyone who presses Run. Named <c>.dll.txt</c> it is compressed like text,
    /// and the worker takes the suffix through <c>refsExtraSuffix</c>.
    /// </remarks>
    let AssemblySuffix = ".txt"

    /// <summary>Where a precompiled library is kept, under the project's cache.</summary>
    let private PrecompiledGroup = "live-example"

    /// <summary>
    /// Compiling a library once, ahead of time, into something a snippet can reference.
    /// </summary>
    /// <param name="key">What the output is keyed under: change it and the work is done again.</param>
    let private slugOf (key: string) =
        use sha = Security.Cryptography.SHA256.Create()

        sha.ComputeHash(Text.Encoding.UTF8.GetBytes key)
        |> Array.take 8
        |> Array.map (fun byte -> byte.ToString "x2")
        |> String.concat ""

    /// <summary>Run <c>fable precompile</c> over a project, and say where it put things.</summary>
    /// <param name="cli">Which Fable to run it with.</param>
    /// <param name="project">The project to compile. Its own files come too, so a site can offer
    /// its readers helpers as well as packages.</param>
    /// <param name="properties">MSBuild properties, handed to Fable as environment variables.</param>
    /// <param name="directory">Where the output is kept.</param>
    let private runPrecompile
        (cli: FableCli)
        (project: string)
        (properties: (string * string) list)
        (directory: string)
        =
        let out = Path.Combine(directory, "out")
        let fableModules = Path.Combine(out, "fable_modules")

        try
            // Fable skips a compile whose output looks up to date, even output from a run that
            // wrote no precompiled_info.json.
            if IO.Directory.Exists out then
                IO.Directory.Delete(out, true)

            IO.Directory.CreateDirectory directory |> ignore

            Log.info
                $"Precompiling %s{Path.GetFileName project} with %s{cli.Describe} - this happens once"

            let executable, before =
                match cli with
                // The separator matters: without it dnx reads Fable's flags as its own.
                | FetchedFable version ->
                    "dotnet",
                    [
                        "dnx"
                        $"fable@%s{version}"
                        "--"
                    ]
                | NamedFable(tool, _) -> tool, []

            let start =
                Diagnostics.ProcessStartInfo(
                    executable,
                    RedirectStandardError = true,
                    RedirectStandardOutput = true,
                    WorkingDirectory = directory
                )

            // Deterministic source paths rewrite the paths inside the assemblies and not the ones
            // precompiled_info.json records, and the browser matches a source file on those.
            start.EnvironmentVariables["DeterministicSourcePaths"] <- "false"

            for name, value in properties do
                start.EnvironmentVariables[name] <- value

            before
            @ [
                "precompile"
                project
                "--outDir"
                "out"
            ]
            |> List.iter start.ArgumentList.Add

            use running = Diagnostics.Process.Start start
            let output = running.StandardOutput.ReadToEnd()
            let complaint = running.StandardError.ReadToEnd()
            running.WaitForExit()

            let precompiledInfo = Path.Combine(fableModules, "precompiled_info.json")

            if running.ExitCode <> 0 then
                let said =
                    if complaint = "" then
                        output
                    else
                        complaint

                Error $"fable precompile failed: %s{said}"
            elif not (File.Exists precompiledInfo) then
                Error "fable precompile wrote no precompiled_info.json"
            else
                Ok fableModules
        with
        | :? ComponentModel.Win32Exception ->
            match cli with
            | FetchedFable version ->
                Error
                    $"dnx could not run fable %s{version}. It comes with the .NET 10 SDK; name a Fable of your own with LiveExample.fableTool if you cannot reach NuGet"
            | NamedFable(tool, _) ->
                Error
                    $"'%s{tool}' could not be started. Check the path, or leave LiveExample.fableTool out and let the pinned Fable be fetched"
        | exn -> Error $"Could not precompile: %s{exn.Message}"

    /// <summary>Precompile a project a site wrote, with everything it references.</summary>
    /// <remarks>Rebuilt when anything in it changes, and otherwise read from the last time.</remarks>
    /// <param name="projectRoot">The root of the site being built, where the output is kept.</param>
    /// <param name="cli">Which Fable to run it with.</param>
    /// <param name="project">The <c>.fsproj</c> to compile.</param>
    /// <param name="properties">The MSBuild properties it is compiled with.</param>
    let precompileProject
        (projectRoot: AbsolutePath)
        (cli: FableCli)
        (project: string)
        (properties: (string * string) list)
        =
        if not (File.Exists project) then
            Error $"'%s{project}' does not exist"
        else

            let stamp =
                match ProjectInputs.read properties project with
                | Ok inputs -> inputs
                | Error message ->
                    Log.debug
                        $"Asking MSBuild what %s{Path.GetFileName project} compiles: %s{message}"

                    let directory = Path.GetDirectoryName project

                    IO.Directory.EnumerateFiles(directory, "*.*", IO.SearchOption.AllDirectories)
                    |> Seq.filter (fun file ->
                        let extension = Path.GetExtension file
                        extension = ".fs" || extension = ".fsx" || extension = ".fsproj"
                    )
                    |> Seq.sort
                    |> Seq.map (fun file -> $"%s{file}:%i{FileInfo(file).LastWriteTimeUtc.Ticks}")
                    |> String.concat ";"

            let described =
                properties
                |> List.sortBy fst
                |> List.map (fun (name, value) -> $"%s{name}=%s{value}")
                |> String.concat ";"

            let slug =
                slugOf
                    $"project:%s{project}:%s{stamp}:properties:%s{described}:fable:%s{cli.Identity}"

            ProjectCache.forgetOthers projectRoot PrecompiledGroup [ slug ]

            let cache =
                ProjectCache.directory projectRoot PrecompiledGroup slug |> AbsolutePath.value

            let modules = Path.Combine(cache, "out", "fable_modules")

            if File.Exists(Path.Combine(modules, "precompiled_info.json")) then
                Ok modules
            else
                runPrecompile cli (Path.GetFullPath project) properties cache

    /// <summary>A source file of a precompiled library.</summary>
    type PrecompiledFile =
        {
            /// The path Fable matches the file on. Fable does not read from it.
            Source: string
            /// The module the file declares.
            RootModule: string
            /// Where its code went. A file with only types or inline members has none.
            OutPath: string option
        }

    /// <summary>An assembly a precompiled library references beyond the ones fable-metadata ships.</summary>
    type PrecompiledReference =
        {
            /// The assembly name, without <c>.dll</c>.
            Name: string
            /// Where the precompile copied it.
            Assembly: string
        }

    /// <summary>What the build knows about a precompiled library, for the browser to be told.</summary>
    /// <remarks>Every path is relative to the precompile's output, which is how
    /// <c>precompiled_info.json</c> records them.</remarks>
    type Precompiled =
        {
            /// The Fable that wrote it. The worker refuses one written by a different Fable.
            CompilerVersion: string
            /// The copy of fable-library its JavaScript imports.
            FableLibDir: string
            /// Its source files.
            Files: PrecompiledFile list
            /// The assemblies it references.
            References: PrecompiledReference list
            /// The first member in each chunk below, which is how the compiler finds the chunk a
            /// name is in. Empty when the library has no inline members.
            InlineExprHeaders: string list
            /// The bodies of those members, in the order the headers name them. F# keeps an inline
            /// body out of the assembly, so without these a snippet calling one does not compile.
            InlineExprChunks: string list
        }

    /// <summary>A path under <paramref name="root" />, written relative to it.</summary>
    let private relativeTo (root: string) (path: string) =
        let root = AbsolutePath.create root

        AbsolutePath.combine root [ path ]
        |> RelativePath.fromRoot root
        |> RelativePath.value

    /// <summary>Read what <c>fable precompile</c> recorded.</summary>
    /// <param name="modules">The <c>fable_modules</c> directory a precompile produced.</param>
    let precompiledInfo (modules: string) =
        let out = Path.GetDirectoryName modules
        let text = File.ReadAllText(Path.Combine(modules, "precompiled_info.json"))
        use document = JsonDocument.Parse text
        let root = document.RootElement

        let relative = relativeTo out

        // An F# option, written as null or as ["Some", value].
        let option (element: JsonElement) =
            match element.ValueKind with
            | JsonValueKind.Array when element.GetArrayLength() = 2 -> Some(element[1].GetString())
            | _ -> None

        let files =
            root.GetProperty("Files").EnumerateObject()
            |> Seq.map (fun file ->
                let value = file.Value

                {
                    Source = file.Name
                    RootModule = value.GetProperty("RootModule").GetString()
                    OutPath = option (value.GetProperty "OutPath") |> Option.map relative
                }
            )
            |> List.ofSeq

        let references =
            match root.TryGetProperty "References" with
            | true, value ->
                value.EnumerateArray()
                |> Seq.map (fun reference ->
                    {
                        Name = reference.GetProperty("Name").GetString()
                        Assembly = relative (reference.GetProperty("Path").GetString())
                    }
                )
                |> List.ofSeq
            | _ -> []

        let headers =
            match root.TryGetProperty "InlineExprHeaders" with
            | true, value -> value.EnumerateArray() |> Seq.map _.GetString() |> List.ofSeq
            | _ -> []

        // The compiler pairs a chunk with the header of the same index.
        let chunks =
            headers
            |> List.mapi (fun index _ ->
                let chunk =
                    Path.Combine(modules, "inline_exprs", $"inline_exprs_%i{index}.browser.json")

                if not (File.Exists chunk) then
                    failwith
                        $"fable precompile recorded %i{List.length headers} chunks of inline members but wrote no %s{Path.GetFileName chunk}"

                relative chunk
            )

        {
            CompilerVersion = root.GetProperty("CompilerVersion").GetString()
            FableLibDir = relative (root.GetProperty("FableLibDir").GetString())
            Files = files
            References = references
            InlineExprHeaders = headers
            InlineExprChunks = chunks
        }

    /// <summary>What a precompile produced, as a short hash of it.</summary>
    /// <param name="modules">The <c>fable_modules</c> directory a precompile produced.</param>
    let precompileTag (modules: string) =
        let out = Path.GetDirectoryName modules

        let carried (file: string) =
            match Path.GetExtension file with
            | ".js"
            | ".json"
            | ".dll" -> true
            | _ -> false

        use sha = Security.Cryptography.SHA256.Create()

        use hashed =
            new Security.Cryptography.CryptoStream(
                IO.Stream.Null,
                sha,
                Security.Cryptography.CryptoStreamMode.Write
            )

        IO.Directory.EnumerateFiles(out, "*.*", IO.SearchOption.AllDirectories)
        |> Seq.filter carried
        |> Seq.map (fun file -> relativeTo out file, file)
        |> Seq.sortBy fst
        |> Seq.iter (fun (relative, file) ->
            let name = Text.Encoding.UTF8.GetBytes relative
            hashed.Write(name, 0, name.Length)
            use reading = File.OpenRead file
            reading.CopyTo hashed
        )

        hashed.FlushFinalBlock()

        sha.Hash
        |> Array.take 8
        |> Array.map (fun byte -> byte.ToString "x2")
        |> String.concat ""

    /// <summary>Where a precompiled library's assembly is, relative to its output.</summary>
    let PrecompiledAssembly = "fable_modules/Fable.Precompiled.dll"

    /// <summary>The bindings to the DOM and the web APIs a snippet can use without a preset.</summary>
    /// <remarks>Each is a NuGet package holding one assembly of the same name. Glutinum.Web
    /// references Glutinum.Types.</remarks>
    let WebReferences =
        [
            "Glutinum.Web", "1.0.0-beta.14"
            "Glutinum.Types", "1.0.0-beta.12"
        ]

    /// <summary>Where one of <see cref="P:Nacara.Plugins.LiveExample.Vendor.WebReferences" /> is
    /// served from, relative to <see cref="P:Nacara.Plugins.LiveExample.Vendor.Directory" />.</summary>
    /// <param name="name">The assembly name.</param>
    /// <param name="version">The version of its package.</param>
    let webAssembly (name: string) (version: string) =
        $"web/%s{name}/%s{version}/%s{name}.dll%s{AssemblySuffix}"

    /// <summary>The precompiled library, as files to emit.</summary>
    /// <remarks>
    /// Everything keeps the shape it was written in, so the relative imports inside it resolve on
    /// their own - except for the copy of fable-library it came with, which is dropped in favour
    /// of the compiler's: they are the same files, and the worker will not load a library built
    /// by a different Fable, so they cannot drift apart.
    /// </remarks>
    /// <param name="layout">Where this build of the compiler and library are served from.</param>
    /// <param name="modules">The <c>fable_modules</c> directory a precompile produced.</param>
    /// <param name="info">What it recorded.</param>
    let precompiledAssets (layout: Layout) (modules: string) (info: Precompiled) =
        let out = Path.GetDirectoryName modules
        let libraryDir = info.FableLibDir.TrimEnd '/'
        let libraryName = Path.GetFileName libraryDir

        let library =
            Regex($@"(?:\.{{1,2}}/)+(?:fable_modules/)?%s{Regex.Escape libraryName}/")

        let target (relative: string) =
            RelativePath.create $"%s{Directory}/%s{layout.Precompiled}/%s{relative}"

        let assembly (relative: string) =
            CopyFile(
                AbsolutePath.create (Path.Combine(out, relative)),
                target $"%s{relative}%s{AssemblySuffix}"
            )

        [
            assembly PrecompiledAssembly

            for reference in info.References do
                assembly reference.Assembly

            for file in IO.Directory.EnumerateFiles(out, "*.js", IO.SearchOption.AllDirectories) do
                let relative = relativeTo out file

                if not (relative.StartsWith(libraryDir + "/")) then
                    let text = library.Replace(File.ReadAllText file, "fable-library-js/")

                    if text.Contains(libraryName + "/") then
                        failwith
                            $"%s{relative} still points at the precompile's own copy of fable-library"

                    WriteText(text, target relative)

            for chunk in info.InlineExprChunks do
                CopyFile(AbsolutePath.create (Path.Combine(out, chunk)), target chunk)
        ]

    /// <summary>What a tarball must hold for the download to count as good.</summary>
    let private sentinel = [ "package.json" ]

    let private npm (scope: string) (name: string) (version: string) =
        let path =
            if scope = "" then
                name
            else
                $"%s{scope}/%s{name}"

        $"https://registry.npmjs.org/%s{path}/-/%s{name}-%s{version}.tgz"

    let standaloneOf version =
        {
            Name = "fable-standalone"
            Version = version
            Url = npm "@fable-org" "fable-standalone" version
            Archive = TarGzip
            Files = sentinel
            Executable = []
            Checksum = None
        }

    let private webOf (name: string, version: string) =
        let id = name.ToLowerInvariant()

        {
            Name = id
            Version = version
            Url =
                $"https://api.nuget.org/v3-flatcontainer/%s{id}/%s{version}/%s{id}.%s{version}.nupkg"
            Archive = Zip
            Files = [ $"%s{name}.dll" ]
            Executable = []
            Checksum = None
        }

    let metadataOf version =
        {
            Name = "fable-metadata"
            Version = version
            Url = npm "@fable-org" "fable-metadata" version
            Archive = TarGzip
            Files = sentinel
            Executable = []
            Checksum = None
        }

    /// <summary>The version npm calls latest, or nothing if it could not be asked.</summary>
    let private latestOf (package: string) =
        try
            use client = new HttpClient(Timeout = TimeSpan.FromSeconds 10.0)

            let json =
                client
                    .GetStringAsync($"https://registry.npmjs.org/-/package/%s{package}/dist-tags")
                    .GetAwaiter()
                    .GetResult()

            let found = Regex.Match(json, "\"latest\"\s*:\s*\"([^\"]+)\"")

            if found.Success then
                Some found.Groups[1].Value
            else
                None
        with _ ->
            None

    /// <summary>What npm calls latest, asked once however often a build wants to know.</summary>
    let private latestPair =
        lazy
            (let major (version: string) =
                match Int32.TryParse(version.Split('.')[0]) with
                | true, value -> value
                | _ -> 0

             let standalone =
                 latestOf "@fable-org/fable-standalone" |> Option.defaultValue StandaloneVersion

             let metadata =
                 latestOf "@fable-org/fable-metadata" |> Option.defaultValue MetadataVersion

             // The browser script speaks one major version of the worker's protocol.
             if major standalone < major StandaloneVersion then
                 Log.info
                     $"Live examples: fable-standalone %s{StandaloneVersion}, fable-metadata %s{MetadataVersion} (npm's latest, %s{standalone}, is older than this plugin supports)"

                 StandaloneVersion, MetadataVersion
             else
                 Log.info
                     $"Live examples: fable-standalone %s{standalone}, fable-metadata %s{metadata} (latest)"

                 standalone, metadata)

    /// <summary>The two versions to fetch, and how they were arrived at.</summary>
    /// <param name="release">What the site asked for.</param>
    let resolve (release: FableRelease) =
        match release with
        | Pinned(standalone, metadata) -> standalone, metadata
        | Latest -> latestPair.Value

    /// <summary>The Fable a build of the compiler was made with, as its own package records it.</summary>
    /// <param name="directory">The fetched fable-standalone package.</param>
    let private fableVersionOf (directory: string) =
        try
            let manifest = Path.Combine(directory, "package.json")

            if not (File.Exists manifest) then
                None
            else
                use document = JsonDocument.Parse(File.ReadAllText manifest)

                match document.RootElement.TryGetProperty "fableVersion" with
                | true, value -> value.GetString() |> Option.ofObj
                | _ -> None
        with _ ->
            None

    /// <summary>The Fable the compiler in the browser was built from.</summary>
    /// <remarks>Read before anything is compiled, which is what lets the same Fable be fetched to do
    /// the compiling. <c>None</c> when the package does not say, which is every build of it before
    /// fable-standalone 3.1.0.</remarks>
    /// <param name="release">Which build of the compiler the site asked for.</param>
    let fableVersion (release: FableRelease) =
        let standaloneVersion, _ = resolve release

        match Tool.resolve (standaloneOf standaloneVersion) with
        | Error _ -> None
        | Ok directory -> fableVersionOf directory

    /// <summary>Whether the Fable that precompiled a library is the one that will read it.</summary>
    /// <remarks>
    /// A precompiled library is only readable by the Fable that wrote it. The worker enforces that
    /// by answering <c>CreateChecker</c> with <c>LoadFailed</c>, which leaves every snippet on the
    /// page without a compiler - so it is worth knowing here, where there is still a build to say
    /// it in and a slower way to carry on.
    /// </remarks>
    /// <param name="browser">What the compiler in the browser is, when it says.</param>
    /// <param name="info">What the precompile recorded.</param>
    let agrees (browser: string option) (info: Precompiled) =
        match browser with
        | None -> Ok()
        | Some browser ->
            let written = info.CompilerVersion

            if written = browser then
                Ok()
            else
                Error
                    $"it was precompiled by Fable %s{written}, and the compiler in the browser is Fable %s{browser}. Leave LiveExample.fableTool out and the matching one is fetched"

    let private under (directory: string) (parts: string list) =
        Path.Combine(directory :: parts |> Array.ofList)

    let private copy source destination =
        CopyFile(AbsolutePath.create source, RelativePath.create $"%s{Directory}/%s{destination}")

    /// <summary>The compiler and what it checks against, as assets to emit.</summary>
    /// <remarks>Colouring is the highlighting plugin's: see
    /// <see cref="M:Nacara.Plugins.TreeSitter.browserAssetsWith" /> for the grammars a snippet is
    /// coloured with.</remarks>
    /// <param name="release">Which build of the compiler to fetch.</param>
    /// <param name="tag">What the precompiled library is, when the site built one.</param>
    /// <returns>The assets, where all of it went, and the Fable this build of the compiler was made
    /// with - or the first reason one could not be had.</returns>
    let assets (release: FableRelease) (tag: string option) =
        let standaloneVersion, metadataVersion = resolve release
        let layout = layout standaloneVersion metadataVersion tag

        match
            Tool.resolve (standaloneOf standaloneVersion), Tool.resolve (metadataOf metadataVersion)
        with
        | Error message, _
        | _, Error message -> Error message
        | Ok standaloneDir, Ok metadataDir ->

            let fable = fableVersionOf standaloneDir

            // The worker does importScripts("bundle.min.js"), so those two share a directory.
            let compiler =
                [
                    copy
                        (under
                            standaloneDir
                            [
                                "package"
                                "dist"
                                "bundle.min.js"
                            ])
                        $"%s{layout.Compiler}/bundle.min.js"
                    copy
                        (under
                            standaloneDir
                            [
                                "package"
                                "dist"
                                "worker.min.js"
                            ])
                        $"%s{layout.Compiler}/worker.min.js"
                    CopyDirectory(
                        AbsolutePath.create (
                            under
                                standaloneDir
                                [
                                    "package"
                                    "dist"
                                    "fable-library-js"
                                ]
                        ),
                        RelativePath.create $"%s{Directory}/%s{layout.Compiler}/fable-library-js"
                    )
                ]

            let assemblies =
                System.IO.Directory.EnumerateFiles(
                    under
                        metadataDir
                        [
                            "package"
                            "lib"
                        ],
                    "*.dll"
                )
                |> Seq.sort
                |> Seq.map (fun path ->
                    copy path $"%s{layout.Refs}/%s{Path.GetFileName path}%s{AssemblySuffix}"
                )
                |> List.ofSeq

            let web =
                WebReferences
                |> List.map (fun (name, version) ->
                    Tool.resolve (webOf (name, version))
                    |> Result.map (fun directory ->
                        copy (Path.Combine(directory, $"%s{name}.dll")) (webAssembly name version)
                    )
                )

            let failed =
                web
                |> List.tryPick (
                    function
                    | Error message -> Some message
                    | Ok _ -> None
                )

            match failed with
            | Some message -> Error message
            | None ->
                let web = web |> List.choose Result.toOption
                Ok(compiler @ assemblies @ web, layout, fable)
