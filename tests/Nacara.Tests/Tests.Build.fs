module Nacara.Tests.Build

open Scriptorium.Nib.Assertion
open Scriptorium.Nib.Snapshot
open type Scriptorium.Quill.Test
open System.IO
open Feliz.ViewEngine
open Nacara.Core
open Nacara.Plugins
open Nacara.Theme
open Nacara.Tests

let private buildFixture () =
    let root = Fixture.copyToTemporaryDirectory ()
    let result = Build.run root Fixture.site
    root, result

let private outputText (root: AbsolutePath) (path: string) =
    File.ReadAllText(Path.Combine(AbsolutePath.value root, "output", path))

/// <summary>A site whose pages link what it was given, which the fixture's own layout does not.</summary>
let private linkedSite =
    let layout (context: PageContext<Fixture.DocFrontMatter>) =
        Html.html
            [
                Html.head
                    [
                        for asset in context.Site.PageAssets do
                            match asset with
                            | Stylesheet path ->
                                Html.link
                                    [
                                        prop.rel "stylesheet"
                                        prop.href (context.Site.UrlOfAsset path)
                                    ]
                            | Script _
                            | InlineScript _ -> Html.none
                    ]
                Html.body [ Html.div [ prop.dangerouslySetInnerHTML context.Content ] ]
            ]

    Site.create "Fixture"
    |> Site.baseUrl "/"
    |> Site.output "output"
    |> Site.stylesheet "assets/site.css"
    |> Site.plugin (Markdown.create ())
    |> Site.collection (
        Collection.create "docs" Fixture.decoder
        |> Collection.source "docs" [ "**/*.md" ]
        |> Collection.title _.Title
        |> Collection.layout layout
    )

let all =
    testList (
        "Build",
        [
            // One file holds these snapshots, so tests writing it at the same time lose all but one.
            testSequenced (
                "rendered pages",
                [
                    test (
                        "the home page renders as expected",
                        fun context ->
                            let root, _ = buildFixture ()
                            context.snapshotWith (id, outputText root "index.html")
                    )
                    test (
                        "a page with code blocks renders as expected",
                        fun context ->
                            let root, _ = buildFixture ()

                            context.snapshotWith (
                                id,
                                outputText root "guide/getting-started/index.html"
                            )
                    )
                    test (
                        "frames, line numbers and collapsing render as expected",
                        fun context ->
                            let root, _ = buildFixture ()
                            context.snapshotWith (id, outputText root "guide/advanced/index.html")
                    )
                ]
            )

            test (
                "a rule a site writes is added after the theme's own",
                fun _ ->
                    let root = Fixture.copyToTemporaryDirectory ()

                    let theme =
                        Theme.defaults
                        |> Theme.css """[data-section="guide"] { --nacara-sidebar-width: 20rem; }"""
                        |> Theme.css "body { font-feature-settings: \"ss01\"; }"

                    let site =
                        Site.create "Fixture"
                        |> Site.baseUrl "/"
                        |> Site.output "output"
                        |> Site.noStaticFiles
                        |> Markdown.register
                        |> Theme.register theme
                        |> Site.collection (Theme.docs theme "docs")

                    Build.run root site |> ignore

                    let html =
                        File.ReadAllText(Path.Combine(AbsolutePath.value root, "output/index.html"))

                    assertThat
                        (html.Contains "--nacara-sidebar-width: 20rem")
                        (tag "the rule reaches the page" >> isTrue)

                    assertThat
                        (html.IndexOf "sidebar-width" < html.IndexOf "font-feature-settings")
                        (tag "and a second call adds to the first" >> isTrue)

                    assertThat
                        (html.LastIndexOf "<link rel=\"stylesheet\"" < html.IndexOf "sidebar-width")
                        (tag "and lands after the theme's own css" >> isTrue)
            )

            test (
                "a menu group past the limit keeps the trail and points at the rest",
                fun _ ->
                    let root = Fixture.copyToTemporaryDirectory ()

                    for index in 1..8 do
                        File.WriteAllText(
                            Path.Combine(AbsolutePath.value root, $"docs/guide/member-%i{index}.md"),
                            $"---\ntitle: Member %i{index}\n---\n\nOne of many.\n"
                        )

                    let menu =
                        [
                            Menu.group
                                "guide/advanced.md"
                                [ for index in 1..8 -> Menu.page $"guide/member-%i{index}.md" ]
                        ]

                    let build (menuLimit: int) (groupLimit: int) =
                        let theme =
                            Theme.defaults
                            |> Theme.menu "guide" menu
                            |> Theme.menuLimit menuLimit
                            |> Theme.menuGroupLimit groupLimit

                        let site =
                            Site.create "Fixture"
                            |> Site.baseUrl "/"
                            |> Site.output "output"
                            |> Site.noStaticFiles
                            |> Markdown.register
                            |> Theme.register theme
                            |> Site.collection (Theme.docs theme "docs")

                        Build.run root site |> ignore

                        File.ReadAllText(
                            Path.Combine(
                                AbsolutePath.value root,
                                "output/guide/member-3/index.html"
                            )
                        )

                    let full = build 1 0

                    assertThat
                        (System.Text.RegularExpressions.Regex.Matches(full, ">Member \\d<").Count)
                        (tag "a group under the limit lists every page it holds"
                         >> isGreaterOrEqual 8)

                    let small = build 500 3

                    assertThat
                        (System.Text.RegularExpressions.Regex.Matches(small, ">Member \\d<").Count)
                        (tag "and so does a large group in a menu the whole of which is small"
                         >> isGreaterOrEqual 8)

                    let pruned = build 1 3

                    assertThat
                        (pruned.Contains ">Member 3<")
                        (tag "past it, the page being read is still there" >> isTrue)

                    assertThat
                        (System.Text.RegularExpressions.Regex.Matches(pruned, ">Member \\d<").Count)
                        (tag "the ones around it are not" >> isLessThan 8)

                    assertThat
                        (pruned.Contains ">7 more<")
                        (tag "and what is left out is counted" >> isTrue)

                    assertThat
                        (pruned.Contains "href=\"/guide/advanced/\"")
                        (tag "pointing at the group's own page, which lists them" >> isTrue)
            )

            test (
                "a pruned menu folds the largest groups away from the page being read",
                fun _ ->
                    let root = Fixture.copyToTemporaryDirectory ()

                    let groups =
                        [
                            "a", 3
                            "b", 4
                            "c", 2
                        ]

                    let write (path: string) (title: string) =
                        File.WriteAllText(
                            Path.Combine(AbsolutePath.value root, $"docs/guide/%s{path}.md"),
                            $"---\ntitle: %s{title}\n---\n\nOne of many.\n"
                        )

                    for name, count in groups do
                        write name $"Group %s{name.ToUpperInvariant()}"

                        for index in 1..count do
                            write
                                $"%s{name}-%i{index}"
                                $"Member %s{name.ToUpperInvariant()}%i{index}"

                    let menu =
                        [
                            for name, count in groups ->
                                Menu.group
                                    $"guide/%s{name}.md"
                                    [
                                        for index in 1..count ->
                                            Menu.page $"guide/%s{name}-%i{index}.md"
                                    ]
                        ]

                    let build (menuLimit: int) (groupLimit: int) =
                        let theme =
                            Theme.defaults
                            |> Theme.menu "guide" menu
                            |> Theme.menuLimit menuLimit
                            |> Theme.menuGroupLimit groupLimit

                        let site =
                            Site.create "Fixture"
                            |> Site.baseUrl "/"
                            |> Site.output "output"
                            |> Site.noStaticFiles
                            |> Markdown.register
                            |> Theme.register theme
                            |> Site.collection (Theme.docs theme "docs")

                        Build.run root site |> ignore

                        File.ReadAllText(
                            Path.Combine(AbsolutePath.value root, "output/guide/a-2/index.html")
                        )

                    let some = build 10 100

                    for index in 1..3 do
                        assertThat
                            (some.Contains $">Member A%i{index}<")
                            (tag $"the group being read keeps Member A%i{index}" >> isTrue)

                    assertThat
                        (some.Contains ">Member B1<")
                        (tag "the largest group beside it is folded" >> isFalse)

                    assertThat
                        (some.Contains ">4 more<" && some.Contains "href=\"/guide/b/\"")
                        (tag "into a count, pointing at its own page" >> isTrue)

                    assertThat
                        (some.Contains ">Member C1<" && some.Contains ">Member C2<")
                        (tag "a smaller one is left whole once the menu fits" >> isTrue)

                    let all = build 1 100

                    assertThat
                        (all.Contains ">Member C1<")
                        (tag "a menu that cannot fit folds every group beside the page" >> isFalse)

                    assertThat (all.Contains ">2 more<") (tag "each into its own count" >> isTrue)

                    let none = build 1 0

                    assertThat
                        (none.Contains ">Member B1<")
                        (tag "a group limit of 0 folds no group" >> isTrue)
            )

            test (
                "a pruned menu is written out whole for the filter to search",
                fun _ ->
                    let root = Fixture.copyToTemporaryDirectory ()

                    for index in 1..8 do
                        File.WriteAllText(
                            Path.Combine(AbsolutePath.value root, $"docs/guide/member-%i{index}.md"),
                            $"---\ntitle: Member %i{index}\n---\n\nOne of many.\n"
                        )

                    let theme =
                        Theme.defaults
                        |> Theme.menu
                            "guide"
                            [
                                Menu.group
                                    "guide/advanced.md"
                                    [ for index in 1..8 -> Menu.page $"guide/member-%i{index}.md" ]
                            ]
                        |> Theme.menuLimit 1
                        |> Theme.menuGroupLimit 3

                    let site =
                        Site.create "Fixture"
                        |> Site.baseUrl "/"
                        |> Site.output "output"
                        |> Site.noStaticFiles
                        |> Markdown.register
                        |> Theme.register theme
                        |> Site.collection (Theme.docs theme "docs")

                    Build.run root site |> ignore

                    let written =
                        File.ReadAllText(
                            Path.Combine(AbsolutePath.value root, "output/assets/menu/guide.json")
                        )

                    for index in 1..8 do
                        assertThat
                            (written.Contains $"Member %i{index}")
                            (tag $"the file holds Member %i{index}, which the page does not"
                             >> isTrue)

                    let html =
                        File.ReadAllText(
                            Path.Combine(
                                AbsolutePath.value root,
                                "output/guide/member-3/index.html"
                            )
                        )

                    assertThat
                        (html.Contains "data-nacara-menu-source=\"/assets/menu/guide.json\"")
                        (tag "and the filter box is told where it is" >> isTrue)

                    let sidebar =
                        System.Text.RegularExpressions.Regex
                            .Match(
                                html,
                                "<nav class=\"nacara-sidebar.*?</nav>",
                                System.Text.RegularExpressions.RegexOptions.Singleline
                            )
                            .Value

                    assertThat
                        (sidebar.Contains ">Member 4<")
                        (tag "since the menu the page holds is only the trail" >> isFalse)
            )

            test (
                "a menu entry names one page or none",
                fun _ ->
                    let root = Fixture.copyToTemporaryDirectory ()

                    File.WriteAllText(
                        Path.Combine(AbsolutePath.value root, "docs/index.md"),
                        "---\ntitle: Docs\n---\n\nThe docs.\n"
                    )

                    let notes =
                        Collection.create "notes" Fixture.decoder
                        |> Collection.producer
                            "notes"
                            (fun _ ->
                                [
                                    GeneratedContent.create
                                        "index.md"
                                        "---\ntitle: Notes\n---\n\nThe notes.\n"
                                ]
                            )
                        |> Collection.routePrefix "notes"
                        |> Collection.title _.Title
                        |> Collection.layout Fixture.layout

                    let theme =
                        Theme.defaults
                        |> Theme.menu
                            "guide"
                            [
                                Menu.page "guide/advanced.md"
                                // Two collections hold an index.md, so this names neither.
                                Menu.page "index.md"
                            ]

                    let site =
                        Site.create "Fixture"
                        |> Site.baseUrl "/"
                        |> Site.output "output"
                        |> Site.noStaticFiles
                        |> Markdown.register
                        |> Theme.register theme
                        |> Site.collection (Theme.docs theme "docs")
                        |> Site.collection notes

                    Build.run root site |> ignore

                    let html =
                        File.ReadAllText(
                            Path.Combine(
                                AbsolutePath.value root,
                                "output/guide/advanced/index.html"
                            )
                        )

                    assertThat
                        (html.Contains "nacara-sidebar__link\" href=\"/guide/advanced/\"")
                        (tag "a path one page answers to is a link" >> isTrue)

                    assertThat
                        (System.Text.RegularExpressions.Regex
                            .Matches(html, "nacara-sidebar__link")
                            .Count)
                        (tag "and one that several answer to is left out, rather than guessed at"
                         >> isEqualTo 1)
            )

            test (
                "a menu group folds, and opens on the page being read",
                fun _ ->
                    let root = Fixture.copyToTemporaryDirectory ()

                    let theme =
                        Theme.defaults
                        |> Theme.menu
                            "guide"
                            [
                                Menu.section
                                    "Section"
                                    [
                                        Menu.section "Open group" [ Menu.page "guide/advanced.md" ]
                                        Menu.section
                                            "Folded group"
                                            [ Menu.page "guide/getting-started.md" ]
                                    ]
                            ]

                    let site =
                        Site.create "Fixture"
                        |> Site.baseUrl "/"
                        |> Site.output "output"
                        |> Site.noStaticFiles
                        |> Markdown.register
                        |> Theme.register theme
                        |> Site.collection (Theme.docs theme "docs")

                    Build.run root site |> ignore

                    let html =
                        File.ReadAllText(
                            Path.Combine(
                                AbsolutePath.value root,
                                "output/guide/advanced/index.html"
                            )
                        )

                    let group (label: string) =
                        let marker = html.IndexOf $"data-nacara-menu-group=\"%s{label}\""
                        let opening = html.LastIndexOf("<details", marker)
                        html.Substring(opening, marker - opening)

                    assertThat
                        ((group "Open group").Contains "open")
                        (tag "the group holding this page is open" >> isTrue)

                    assertThat
                        ((group "Folded group").Contains "open")
                        (tag "and the one that does not is folded" >> isFalse)

                    assertThat
                        (html.Contains "nacara-sidebar__group-title")
                        (tag "a nested group is something a reader can open and close" >> isTrue)
            )

            test (
                "a written page can link to a generated one",
                fun _ ->
                    let root = Fixture.copyToTemporaryDirectory ()

                    File.WriteAllText(
                        Path.Combine(AbsolutePath.value root, "docs/points-at.md"),
                        "---\ntitle: Points at\n---\n\nSee [the note](../notes/hello.md).\n"
                    )

                    let notes =
                        Collection.create "notes" Fixture.decoder
                        |> Collection.producer
                            "notes"
                            (fun _ ->
                                [
                                    GeneratedContent.create
                                        "hello.md"
                                        "---\ntitle: Hello\n---\n\nMade up on the spot.\n"
                                ]
                            )
                        |> Collection.title _.Title
                        |> Collection.layout Fixture.layout

                    let result = Build.run root (Fixture.site |> Site.collection notes)

                    assertThat
                        (result.Diagnostics
                         |> List.exists (fun item -> item.Code = "markdown/link-target-missing"))
                        (tag "the link resolves" >> isFalse)

                    let html =
                        File.ReadAllText(
                            Path.Combine(AbsolutePath.value root, "output/points-at/index.html")
                        )

                    assertThat
                        (html.Contains ".md\"")
                        (tag "no markdown path survives into the output" >> isFalse)

                    assertThat
                        (html.Contains "hello")
                        (tag "and the link names the page it found" >> isTrue)
            )

            test (
                "a step is titled, numbered and ordered",
                fun _ ->
                    let root = Fixture.copyToTemporaryDirectory ()

                    File.WriteAllText(
                        Path.Combine(AbsolutePath.value root, "docs/steps.md"),
                        "---\ntitle: Steps\n---\n\n## Install it\n\n:::steps\n\n### Describe the field\n\nAny record works.\n\n### Draw it\n\nThe render function receives it.\n\n:::\n"
                    )

                    let result = Build.run root Fixture.site

                    let html =
                        File.ReadAllText(
                            Path.Combine(AbsolutePath.value root, "output/steps/index.html")
                        )

                    assertThat
                        (html.Contains """<ol class="nacara-steps">""")
                        (tag "the sequence is a list, so it survives with CSS off" >> isTrue)

                    assertThat
                        (html.Contains
                            """<span class="nacara-steps__number" aria-hidden="true">Step 01</span>""")
                        (tag "each step carries its number, unannounced beside the list's own"
                         >> isTrue)

                    assertThat (html.Contains "Step 02") (tag "which counts up" >> isTrue)

                    assertThat
                        (html.Contains
                            """<h3 id="describe-the-field" class="nacara-steps__title">Describe the field""")
                        (tag "the heading of a step becomes its title, one level under the block"
                         >> isTrue)

                    assertThat
                        (html.Contains "href=\"#describe-the-field\"")
                        (tag "which keeps its anchor, so the table of contents still reaches it"
                         >> isTrue)

                    assertThat
                        (html.Contains "nacara-step-bullet")
                        (tag "and nothing draws a numbered circle any more" >> isFalse)

                    assertThat
                        (result.Diagnostics
                         |> List.exists (fun item -> item.Code.StartsWith "steps"))
                        (tag "a block written the way the docs say reports nothing" >> isFalse)
            )

            test (
                "steps under a deeper heading take a deeper title",
                fun _ ->
                    let root = Fixture.copyToTemporaryDirectory ()

                    File.WriteAllText(
                        Path.Combine(AbsolutePath.value root, "docs/deep.md"),
                        "---\ntitle: Deep\n---\n\n## Section\n\n### Part\n\n:::steps\n\n### Do it\n\nWords.\n\n:::\n"
                    )

                    Build.run root Fixture.site |> ignore

                    let html =
                        File.ReadAllText(
                            Path.Combine(AbsolutePath.value root, "output/deep/index.html")
                        )

                    assertThat
                        (html.Contains """<h4 id="do-it" class="nacara-steps__title">Do it""")
                        (tag "the title sits under the heading the block sits under" >> isTrue)
            )

            test (
                "a step with no title of its own is still a step",
                fun _ ->
                    let root = Fixture.copyToTemporaryDirectory ()

                    File.WriteAllText(
                        Path.Combine(AbsolutePath.value root, "docs/untitled.md"),
                        "---\ntitle: Untitled\n---\n\n:::steps\n\n1. Create the project\n2. Write a page\n\n:::\n"
                    )

                    let result = Build.run root Fixture.site

                    let html =
                        File.ReadAllText(
                            Path.Combine(AbsolutePath.value root, "output/untitled/index.html")
                        )

                    assertThat
                        (html.Contains
                            """<span class="nacara-steps__number" aria-hidden="true">Step 01</span>""")
                        (tag "what was written still renders" >> isTrue)

                    assertThat
                        (html.Contains "nacara-steps__title")
                        (tag "with no title invented for it" >> isFalse)

                    assertThat
                        (result.Diagnostics
                         |> List.exists (fun item -> item.Code.StartsWith "markdown/steps"))
                        (tag "and nothing is said about how the page should have been written"
                         >> isFalse)
            )

            test (
                "steps inside steps are refused",
                fun _ ->
                    let root = Fixture.copyToTemporaryDirectory ()

                    File.WriteAllText(
                        Path.Combine(AbsolutePath.value root, "docs/nested.md"),
                        "---\ntitle: Nested\n---\n\n::::steps\n\n### Outer\n\n:::steps\n\n### Inner\n\nWords.\n\n:::\n\n::::\n"
                    )

                    let result = Build.run root Fixture.site

                    assertThat
                        (result.Diagnostics
                         |> List.exists (fun item -> item.Code = "markdown/steps-nested"))
                        (tag "the numbering of one sequence inside another is refused" >> isTrue)

                    let html =
                        File.ReadAllText(
                            Path.Combine(AbsolutePath.value root, "output/nested/index.html")
                        )

                    assertThat
                        (html.Contains "Inner")
                        (tag "and what was written is still shown" >> isTrue)
            )

            test (
                "a file tree says which entries are directories",
                fun _ ->
                    let root = Fixture.copyToTemporaryDirectory ()

                    File.WriteAllText(
                        Path.Combine(AbsolutePath.value root, "docs/tree.md"),
                        "---\ntitle: Tree\n---\n\n:::filetree\n- src\n  - Program.fs\n- empty/\n- README.md\n:::\n"
                    )

                    Build.run root Fixture.site |> ignore

                    let html =
                        File.ReadAllText(
                            Path.Combine(AbsolutePath.value root, "output/tree/index.html")
                        )

                    assertThat
                        (html.Contains
                            """data-kind="directory"><details class="nacara-file-tree__folder""")
                        (tag "an entry holding a list is a directory" >> isTrue)

                    assertThat
                        (html.Contains """open><summary class="nacara-file-tree__name">src""")
                        (tag "that opens, with its name as the summary" >> isTrue)

                    assertThat
                        (html.Contains
                            "data-kind=\"directory\"><span class=\"nacara-file-tree__name\">empty<")
                        (tag "so is one written with a trailing slash, which is not shown back"
                         >> isTrue)

                    assertThat
                        (html.Contains
                            "data-kind=\"file\"><span class=\"nacara-file-tree__name\">README.md")
                        (tag "and everything else is a file" >> isTrue)
            )

            test (
                "a page can say it is not part of a sequence",
                fun _ ->
                    let read yaml =
                        match Yaml.decode DocFrontMatter.decoder yaml with
                        | Ok frontMatter -> DocFrontMatter.toDocPage frontMatter
                        | Error error -> failwith $"%A{error}"

                    let standalone = read "title: Standalone\npageNav: false"

                    assertThat
                        standalone.ShowPageNav
                        (tag "pageNav: false drops previous and next" >> isFalse)

                    assertThat
                        (standalone.ShowMenu, standalone.ShowToc)
                        (tag "and leaves the rest of the page alone" >> isEqualTo (true, true))

                    assertThat
                        (read "title: Ordinary").ShowPageNav
                        (tag "a page that says nothing keeps them" >> isTrue)
            )

            test (
                "a page says what its menu does",
                fun _ ->
                    let read yaml =
                        match Yaml.decode DocFrontMatter.decoder yaml with
                        | Ok frontMatter -> DocFrontMatter.toDocPage frontMatter
                        | Error error -> failwith $"%A{error}"

                    let ordinary = read "title: Ordinary"

                    assertThat
                        (ordinary.MenuFilter, ordinary.MenuMemory)
                        (tag "left out, the theme decides whether to filter, and folding carries"
                         >> isEqualTo (None, true))

                    assertThat
                        (read "title: Reference\nmenuFilter: true").MenuFilter
                        (tag "menuFilter: true asks for the box" >> isEqualTo (Some true))

                    assertThat
                        (read "title: Short\nmenuFilter: false").MenuFilter
                        (tag "menuFilter: false refuses it" >> isEqualTo (Some false))

                    assertThat
                        (read "title: Reference\nmenuMemory: false").MenuMemory
                        (tag "menuMemory: false opens the menu the same way on every page"
                         >> isFalse)
            )

            test (
                "check renders everything and writes nothing",
                fun _ ->
                    let root = Fixture.copyToTemporaryDirectory ()
                    let output = Path.Combine(AbsolutePath.value root, "output")
                    let result = Build.check root Fixture.site

                    assertThat
                        (List.length result.Pages)
                        (tag "every page was built" >> isEqualTo 3)

                    assertThat result.Succeeded (tag "and the site is sound" >> isTrue)

                    assertThat
                        (Directory.Exists output
                         && Directory.EnumerateFiles(output, "*", SearchOption.AllDirectories)
                            |> Seq.isEmpty
                            |> not)
                        (tag "with nothing put on disk" >> isFalse)

                    assertThat
                        (result.WrittenFiles > 0)
                        (tag "and what it would have written is known" >> isTrue)
            )

            test (
                "check leaves a site that is already built alone",
                fun _ ->
                    let root = Fixture.copyToTemporaryDirectory ()
                    let output = Path.Combine(AbsolutePath.value root, "output")
                    Build.run root Fixture.site |> ignore
                    let before = Directory.GetFiles(output, "*", SearchOption.AllDirectories)

                    let written =
                        before |> Array.map (fun file -> file, File.GetLastWriteTimeUtc file)

                    Build.check root Fixture.site |> ignore

                    assertThat
                        (written
                         |> Array.forall (fun (file, at) -> File.GetLastWriteTimeUtc file = at))
                        (tag "not one file was touched" >> isTrue)
            )

            test (
                "a language no highlighter covers is reported where it is written",
                fun _ ->
                    let root = Fixture.copyToTemporaryDirectory ()

                    File.WriteAllText(
                        Path.Combine(AbsolutePath.value root, "docs/fences.md"),
                        "---\ntitle: Fences\n---\n\n```gleam\npub fn main() { 1 }\n```\n\n```text\nplain on purpose\n```\n"
                    )

                    let result = Build.check root Fixture.site

                    let reported =
                        result.Diagnostics
                        |> List.filter (fun item -> item.Code = "markdown/unknown-language")

                    assertThat
                        (List.length reported)
                        (tag "the language nobody covers, and only it" >> isEqualTo 1)

                    assertThat
                        (reported |> List.map (fun item -> item.Span |> Option.map _.Line))
                        (tag "at the line the fence is on" >> isEqualTo [ Some 5 ])
            )

            test (
                "inline code says its language the way a fence does",
                fun _ ->
                    let root = Fixture.copyToTemporaryDirectory ()

                    File.WriteAllText(
                        Path.Combine(AbsolutePath.value root, "docs/inline.md"),
                        "---\ntitle: Inline\n---\n\nA `let a = 1{:fsharp}` B `let b = 2`{fsharp} "
                        + "C `let c = 3`{lang=fsharp} D `{:js}` E `plain`{disabled} F `let d = 4{:gleam}`\n"
                    )

                    let result = Build.run root Fixture.site
                    let html = outputText root "inline/index.html"

                    /// What one of the code spans rendered as, found by the letter before it.
                    let span (letter: string) =
                        let opening = html.IndexOf($"%s{letter} <code")
                        let closing = html.IndexOf("</code>", opening)

                        html.Substring(
                            opening + letter.Length + 1,
                            closing - opening - letter.Length + 6
                        )

                    let letters =
                        [
                            "A"
                            "B"
                            "C"
                        ]

                    for letter in letters do
                        assertThat
                            ((span letter).Contains "<span class=\"tok-keyword\">let</span>")
                            (tag $"%s{letter} is coloured" >> isTrue)

                    assertThat
                        ((span "A").Contains "{:fsharp}")
                        (tag "the marker is not left in the text" >> isFalse)

                    assertThat
                        ((span "B").Contains "fsharp")
                        (tag "a claimed attribute is consumed" >> isFalse)

                    assertThat
                        (span "D")
                        (tag "a marker with nothing before it is text"
                         >> isEqualTo "<code>{:js}</code>")

                    assertThat
                        ((span "E").Contains "disabled=\"\"")
                        (tag "an attribute nobody claims is left alone" >> isTrue)

                    let reported =
                        result.Diagnostics
                        |> List.filter (fun item -> item.Code = "markdown/unknown-language")

                    assertThat
                        (List.length reported)
                        (tag "the language nobody covers, and only it" >> isEqualTo 1)
            )

            test (
                "a plugin knows the build it configures, reports from there, and names files to follow",
                fun _ ->
                    let root = Fixture.copyToTemporaryDirectory ()

                    let outside =
                        AbsolutePath.create (Path.Combine(Path.GetTempPath(), "nacara-motion.json"))

                    let seen = ResizeArray<AbsolutePath * bool>()

                    let plugin =
                        { new IPlugin with
                            member _.Name = "motion"

                            member _.Configure registry =
                                seen.Add(registry.Context.ProjectRoot, registry.Context.IsWatch)

                                registry.Context.Diagnostics.Add(
                                    Diagnostic.warning
                                        "not-translated"
                                        "One hover is not translated"
                                )

                                registry |> Registry.watch [ outside ]
                        }

                    let result =
                        Build.runWatch (BuildCache()) root (Fixture.site |> Site.plugin plugin)

                    assertThat
                        (List.ofSeq seen)
                        (tag "it is told the project root, and that it is serving"
                         >> isEqualTo [ root, true ])

                    assertThat
                        (result.Diagnostics
                         |> List.exists (fun item -> item.Code = "motion/not-translated"))
                        (tag "what it reports is stamped with its name" >> isTrue)

                    assertThat result.Succeeded (tag "and a warning lets the build go on" >> isTrue)

                    assertThat
                        result.Watched
                        (tag "the file it reads outside the project is followed"
                         >> isEqualTo [ outside ])
            )

            test (
                "a plugin can add a command of its own",
                fun _ ->
                    let ran = ResizeArray<string>()

                    let plugin =
                        { new IPlugin with
                            member _.Name = "greeter"

                            member _.Configure registry =
                                registry
                                |> Registry.command (
                                    PluginCommand.create
                                        "greet"
                                        "Say hello"
                                        (fun context ->
                                            ran.AddRange context.Arguments
                                            0
                                        )
                                )
                        }

                    let registry = Registry.ofPlugins Registry.empty.Context [ plugin ]

                    assertThat
                        (registry.Commands |> List.map _.Name)
                        (tag "the command is there to be found" >> isEqualTo [ "greet" ])

                    let command = List.head registry.Commands

                    assertThat
                        command.Source
                        (tag "and knows which plugin brought it" >> isEqualTo "greeter")

                    assertThat command.Help (tag "with room for its own usage" >> isEqualTo None)

                    assertThat
                        (command |> PluginCommand.help "greet [name]" |> _.Help)
                        (tag "which a plugin fills in" >> isEqualTo (Some "greet [name]"))

                    let root = AbsolutePath.create "/tmp"

                    assertThat
                        (command.Run
                            {
                                Site = Site.toInfo (Site.create "Greeting")
                                ProjectRoot = root
                                OutputDirectory = AbsolutePath.combine root [ "output" ]
                                Arguments =
                                    [
                                        "--loudly"
                                        "world"
                                    ]
                            })
                        (tag "and running it returns its exit code" >> isEqualTo 0)

                    assertThat
                        (List.ofSeq ran)
                        (tag "with the arguments passed through untouched"
                         >> isEqualTo
                             [
                                 "--loudly"
                                 "world"
                             ])
            )

            test (
                "a plugin can add a Markdig extension of its own",
                fun _ ->
                    let root = Fixture.copyToTemporaryDirectory ()

                    File.WriteAllText(
                        Path.Combine(AbsolutePath.value root, "docs/smart.md"),
                        "---\ntitle: Smart\n---\n\nHe said \"hello\" to her.\n"
                    )

                    let quotes =
                        { new IPlugin with
                            member _.Name = "smarty"

                            member _.Configure registry =
                                registry
                                |> Registry.extra (
                                    Markdig.Extensions.SmartyPants.SmartyPantsExtension(
                                        Markdig.Extensions.SmartyPants.SmartyPantOptions()
                                    )
                                    :> Markdig.IMarkdownExtension
                                )
                        }

                    Build.run root (Fixture.site |> Site.plugin quotes) |> ignore

                    let html =
                        File.ReadAllText(
                            Path.Combine(AbsolutePath.value root, "output/smart/index.html")
                        )

                    assertThat
                        (html.Contains "&ldquo;hello&rdquo;")
                        (tag "the extension the plugin registered ran" >> isTrue)
            )

            test (
                "a preview shows the source and what it renders as",
                fun _ ->
                    let root = Fixture.copyToTemporaryDirectory ()

                    File.WriteAllText(
                        Path.Combine(AbsolutePath.value root, "docs/preview.md"),
                        "---\ntitle: Preview\n---\n\n:::::preview\n````markdown\n:::note Careful\nWatch out.\n:::\n````\n:::::\n"
                    )

                    Build.run root Fixture.site |> ignore

                    let html =
                        File.ReadAllText(
                            Path.Combine(AbsolutePath.value root, "output/preview/index.html")
                        )

                    assertThat
                        (html.Contains "nacara-preview__result")
                        (tag "the example is rendered below its source" >> isTrue)

                    assertThat
                        (html.Contains "data-kind=\"note\"")
                        (tag "as the callout it describes, not as text" >> isTrue)

                    assertThat
                        (html.Contains ":::note Careful")
                        (tag "and the markdown that produced it is on the page" >> isTrue)
            )

            test (
                "a preview of html is inserted as it is",
                fun _ ->
                    let root = Fixture.copyToTemporaryDirectory ()

                    File.WriteAllText(
                        Path.Combine(AbsolutePath.value root, "docs/raw-preview.md"),
                        "---\ntitle: Raw preview\n---\n\n::::preview\n```html\n<span class=\"badge\">New</span>\n```\n::::\n"
                    )

                    Build.run root Fixture.site |> ignore

                    let html =
                        File.ReadAllText(
                            Path.Combine(AbsolutePath.value root, "output/raw-preview/index.html")
                        )

                    assertThat
                        (html.Contains "<span class=\"badge\">New</span>")
                        (tag "a component with no markdown syntax can still be shown" >> isTrue)
            )

            test (
                "a group can be the page that introduces what it holds",
                fun _ ->
                    let root = Fixture.copyToTemporaryDirectory ()

                    let theme =
                        Theme.defaults
                        |> Theme.menu
                            "guide"
                            [
                                Menu.section
                                    "Section"
                                    [
                                        Menu.group
                                            "guide/advanced.md"
                                            [
                                                Menu.page "guide/getting-started.md"
                                                |> Menu.badge "New"
                                            ]
                                    ]
                            ]

                    let site =
                        Site.create "Fixture"
                        |> Site.baseUrl "/"
                        |> Site.output "output"
                        |> Site.noStaticFiles
                        |> Markdown.register
                        |> Theme.register theme
                        |> Site.collection (Theme.docs theme "docs")

                    Build.run root site |> ignore

                    let html =
                        File.ReadAllText(
                            Path.Combine(
                                AbsolutePath.value root,
                                "output/guide/getting-started/index.html"
                            )
                        )

                    assertThat
                        (html.Contains "nacara-sidebar__group-link\" href=\"/guide/advanced/\"")
                        (tag "the group's label links to its own page" >> isTrue)

                    assertThat
                        (html.Contains "nacara-sidebar__link\" href=\"/guide/advanced/\"")
                        (tag "it is not also listed inside itself" >> isFalse)

                    assertThat
                        (html.Contains "<span class=\"nacara-badge\" data-kind=\"new\">New</span>")
                        (tag "and an entry wears the badge its site gave it" >> isTrue)
            )

            test (
                "a site with no 404 page gets the theme's",
                fun _ ->
                    let root = Fixture.copyToTemporaryDirectory ()
                    let site = Fixture.site |> Theme.register Theme.defaults
                    let cache = BuildCache()
                    Build.runWith cache root site |> ignore

                    let path = Path.Combine(AbsolutePath.value root, "output/404.html")
                    assertThat (File.Exists path) (tag "the theme writes one" >> isTrue)

                    let html = File.ReadAllText path

                    assertThat
                        (html.Contains "Page not found")
                        (tag "with something to read" >> isTrue)

                    assertThat
                        (html.Contains "nacara-navbar")
                        (tag "and the site around it" >> isTrue)

                    let again = Build.runWith cache root site

                    assertThat
                        again.WrittenFiles
                        (tag "and rebuilding does not touch it" >> isEqualTo 0)
            )

            test (
                "a site's own 404 page wins over the theme's",
                fun _ ->
                    let root = Fixture.copyToTemporaryDirectory ()

                    File.WriteAllText(
                        Path.Combine(AbsolutePath.value root, "docs/404.md"),
                        "---\ntitle: Lost\n---\n\nMine, not the theme's.\n"
                    )

                    let site =
                        Site.create "Fixture"
                        |> Site.baseUrl "/"
                        |> Site.output "output"
                        |> Site.noStaticFiles
                        |> Markdown.register
                        |> Theme.register Theme.defaults
                        |> Site.collection (
                            Fixture.docs
                            |> Collection.route (fun page ->
                                if RelativePath.value page.RelativePath = "404.md" then
                                    Route.file page.Locale "404.html"
                                else
                                    Collection.defaultRoute page
                            )
                        )

                    let result = Build.run root site

                    let html =
                        File.ReadAllText(Path.Combine(AbsolutePath.value root, "output/404.html"))

                    assertThat
                        (html.Contains "Mine, not the theme")
                        (tag "the site's page is the one written" >> isTrue)

                    assertThat
                        (result.Diagnostics
                         |> List.forall (fun item -> item.Code <> "nacara/duplicate-output"))
                        (tag "and the theme stands down rather than fighting it for the file"
                         >> isTrue)
            )

            test (
                "a page can be written as a file rather than a directory",
                fun _ ->
                    let root = Fixture.copyToTemporaryDirectory ()

                    File.WriteAllText(
                        Path.Combine(AbsolutePath.value root, "docs/404.md"),
                        "---\ntitle: Not found\n---\n\nNothing here.\n"
                    )

                    let site =
                        Site.create "Fixture"
                        |> Site.baseUrl "/"
                        |> Site.output "output"
                        |> Site.noStaticFiles
                        |> Markdown.register
                        |> Site.collection (
                            Fixture.docs
                            |> Collection.route (fun page ->
                                if RelativePath.value page.RelativePath = "404.md" then
                                    Route.file page.Locale "404.html"
                                else
                                    Collection.defaultRoute page
                            )
                        )

                    Build.run root site |> ignore
                    let output = Path.Combine(AbsolutePath.value root, "output")

                    assertThat
                        (File.Exists(Path.Combine(output, "404.html")))
                        (tag "written where it is named" >> isTrue)

                    assertThat
                        (File.Exists(Path.Combine(output, "404/index.html")))
                        (tag "and not as a directory, which no host would use" >> isFalse)
            )

            test (
                "a file nothing knows how to read is reported",
                fun _ ->
                    let root = Fixture.copyToTemporaryDirectory ()

                    let site =
                        Site.create "Bare"
                        |> Site.output "output"
                        |> Site.noStaticFiles
                        |> Site.collection Fixture.docs

                    let result = Build.run root site

                    assertThat result.Succeeded (tag "the build fails" >> isFalse)

                    match
                        result.Diagnostics
                        |> List.tryFind (fun item ->
                            item.Code = "nacara/unknown-front-matter-format"
                        )
                    with
                    | None -> assertThat false (tag "and says nothing can read the file" >> isTrue)
                    | Some diagnostic ->
                        assertThat
                            (diagnostic.Message.Contains ".md")
                            (tag "naming the kind of file" >> isTrue)

                        assertThat
                            diagnostic.Hint.IsSome
                            (tag "and pointing at the plugin that would" >> isTrue)
            )

            test (
                "two formats claiming one extension is reported, and the last wins",
                fun _ ->
                    let root = Fixture.copyToTemporaryDirectory ()

                    File.WriteAllText(
                        Path.Combine(AbsolutePath.value root, "docs/curly.md"),
                        "{{{\ntitle: Curly\n}}}\n\nBody.\n"
                    )

                    let curly =
                        { new IPlugin with
                            member _.Name = "curly"

                            member _.Configure registry =
                                registry
                                |> Registry.frontMatter
                                    {
                                        Name = "curly"
                                        Extensions = [ ".md" ]
                                        Opening = "{{{"
                                        Closing = "}}}"
                                        Wrapper = None
                                    }
                        }

                    let result = Build.run root (Fixture.site |> Site.plugin curly)

                    assertThat
                        (result.Diagnostics
                         |> List.exists (fun item ->
                             item.Code = "nacara/duplicate-front-matter-format"
                         ))
                        (tag "the clash is reported" >> isTrue)

                    assertThat
                        (result.Pages |> List.exists (fun page -> page.Title = "Curly"))
                        (tag "and the last format registered is the one used" >> isTrue)
            )

            test (
                "a missing minifier is a warning, not a failed build",
                fun _ ->
                    let root = Fixture.copyToTemporaryDirectory ()

                    let site =
                        Fixture.site
                        |> Site.plugin (
                            { new IPlugin with
                                member _.Name = "css"

                                member _.Configure registry =
                                    registry
                                    |> Registry.asset (
                                        WriteText(
                                            "body { color: red }",
                                            RelativePath.create "assets/x.css"
                                        )
                                    )
                            }
                        )
                        |> LightningCss.registerWith (fun options ->
                            { options with
                                BinaryPath = Some "/nonexistent/lightningcss"
                            }
                        )

                    let result = Build.run root site

                    assertThat result.Succeeded (tag "the build still succeeds" >> isTrue)

                    assertThat
                        (result.Diagnostics
                         |> List.exists (fun item -> item.Code = "lightningcss/css-not-minified"))
                        (tag "and says why the css is not minified" >> isTrue)

                    assertThat
                        (File.ReadAllText(
                            Path.Combine(AbsolutePath.value root, "output/assets/x.css")
                        ))
                        (tag "with the stylesheet shipped unchanged"
                         >> isEqualTo "body { color: red }")
            )

            test (
                "a text asset is transformed on its way out",
                fun _ ->
                    let root = Fixture.copyToTemporaryDirectory ()

                    let plugin =
                        { new IPlugin with
                            member _.Name = "shouty"

                            member _.Configure registry =
                                registry
                                |> Registry.asset (
                                    WriteText(
                                        "body { color: red }",
                                        RelativePath.create "assets/x.css"
                                    )
                                )
                                |> Registry.asset (
                                    WriteText("hello", RelativePath.create "assets/x.txt")
                                )
                                |> Registry.assetTransform
                                    {
                                        Name = "shout"
                                        Extensions = [ ".css" ]
                                        Transform =
                                            fun context -> context.Content.ToUpperInvariant()
                                    }
                        }

                    Build.run root (Fixture.site |> Site.plugin plugin) |> ignore

                    let read name =
                        File.ReadAllText(
                            Path.Combine(AbsolutePath.value root, "output/assets/" + name)
                        )

                    assertThat
                        (read "x.css")
                        (tag "the stylesheet went through the transform"
                         >> isEqualTo "BODY { COLOR: RED }")

                    assertThat (read "x.txt") (tag "and nothing else did" >> isEqualTo "hello")
            )

            test (
                "register is exactly Site.plugin of create",
                fun _ ->
                    let sugared = Site.create "Docs" |> Markdown.register
                    let explicit = Site.create "Docs" |> Site.plugin (Markdown.create ())

                    assertThat
                        (List.length sugared.Plugins)
                        (tag "the same number of plugins"
                         >> isEqualTo (List.length explicit.Plugins))

                    assertThat
                        (sugared.Plugins |> List.map _.Name)
                        (tag "and the same plugin"
                         >> isEqualTo (explicit.Plugins |> List.map _.Name))
            )

            test (
                "a build produces one page per markdown file",
                fun _ ->
                    let _, result = buildFixture ()

                    assertThat
                        (List.length result.Pages)
                        (tag "three markdown files, three pages" >> isEqualTo 3)

                    assertThat result.Succeeded (tag "the fixture builds without errors" >> isTrue)
            )

            test (
                "pages are written as directory-style urls",
                fun _ ->
                    let root, _ = buildFixture ()
                    let output = Path.Combine(AbsolutePath.value root, "output")

                    assertThat
                        (File.Exists(Path.Combine(output, "index.html")))
                        (tag "the home page" >> isTrue)

                    assertThat
                        (File.Exists(Path.Combine(output, "guide/getting-started/index.html")))
                        (tag "a nested page" >> isTrue)
            )

            test (
                "static files are copied",
                fun _ ->
                    let root, _ = buildFixture ()

                    assertThat
                        (File.Exists(Path.Combine(AbsolutePath.value root, "output/humans.txt")))
                        (tag "humans.txt" >> isTrue)
            )

            test (
                "markdown links are rewritten to routes",
                fun _ ->
                    let root, _ = buildFixture ()
                    let html = outputText root "guide/getting-started/index.html"

                    assertThat
                        (html.Contains "href=\"/\"")
                        (tag "a link to ../index.md becomes the site root" >> isTrue)

                    assertThat
                        (html.Contains "href=\"/guide/advanced/#going-further\"")
                        (tag "an anchor link keeps its fragment" >> isTrue)

                    assertThat
                        (html.Contains ".md\"")
                        (tag "no link still points at a markdown file" >> isFalse)
            )

            test (
                "a link to nothing fails the build",
                fun _ ->
                    let root = Fixture.copyToTemporaryDirectory ()

                    File.WriteAllText(
                        Path.Combine(AbsolutePath.value root, "docs/broken.md"),
                        "---\ntitle: Broken\n---\n\nSee [the missing page](nowhere.md).\n"
                    )

                    let result = Build.run root Fixture.site
                    assertThat result.Succeeded (tag "an unresolved link is an error" >> isFalse)

                    assertThat
                        (result.Diagnostics
                         |> List.exists (fun item -> item.Code = "markdown/link-target-missing"))
                        (tag "and it is reported as markdown/link-target-missing" >> isTrue)
            )

            test (
                "a link to a missing anchor fails the build",
                fun _ ->
                    let root = Fixture.copyToTemporaryDirectory ()

                    File.WriteAllText(
                        Path.Combine(AbsolutePath.value root, "docs/anchor.md"),
                        "---\ntitle: Anchor\n---\n\nSee [the missing anchor](guide/advanced.md#nope).\n"
                    )

                    let result = Build.run root Fixture.site

                    assertThat
                        (result.Diagnostics
                         |> List.exists (fun item -> item.Code = "markdown/anchor-missing"))
                        (tag "anchors are checked once every page has been rendered" >> isTrue)
            )

            test (
                "a link to an anchor below the table of contents levels is fine",
                fun _ ->
                    let root = Fixture.copyToTemporaryDirectory ()

                    File.WriteAllText(
                        Path.Combine(AbsolutePath.value root, "docs/deep.md"),
                        "---\ntitle: Deep\n---\n\n#### A small heading\n\nSee [it](deep.md#a-small-heading).\n"
                    )

                    let result = Build.run root Fixture.site

                    assertThat
                        (result.Diagnostics
                         |> List.exists (fun item -> item.Code = "markdown/anchor-missing"))
                        (tag "the anchor exists on the page, so nothing is reported" >> isFalse)
            )

            test (
                "braces that hold no attributes stay in the text",
                fun _ ->
                    let root = Fixture.copyToTemporaryDirectory ()

                    File.WriteAllText(
                        Path.Combine(AbsolutePath.value root, "docs/braces.md"),
                        String.concat
                            "\n\n"
                            [
                                "---\ntitle: Braces\n---"
                                "## spaced { }"
                                "## tight {}"
                                "## escaped \\{ x }"
                                "## `code { x = 1 }`"
                                "## ``double ` { x }`` {#double}"
                                "## both { } {#named}"
                                "## styled {.lead}"
                                "A paragraph { }"
                                "Another one {.note}"
                            ]
                    )

                    Build.run root Fixture.site |> ignore
                    let html = outputText root "braces/index.html"

                    for name, (expected: string) in
                        [
                            "empty braces", ">spaced { }<"
                            "braces with nothing between them", ">tight {}<"
                            "an escaped brace", ">escaped { x }<"
                            "braces in a code span", "<code>code { x = 1 }</code>"
                            "an id after a code span",
                            "<h2 id=\"double\"><code>double ` { x }</code>"
                            "an id after empty braces", "<h2 id=\"named\">both { }<"
                            "a class on a heading", "class=\"lead\">styled<"
                            "empty braces in a paragraph", "<p>A paragraph { }</p>"
                            "a class on a paragraph", "<p class=\"note\">Another one"
                        ] do
                        assertThat (html.Contains expected) (tag name >> isTrue)
            )

            test (
                "headings keep the letters they are written with",
                fun _ ->
                    let root = Fixture.copyToTemporaryDirectory ()

                    File.WriteAllText(
                        Path.Combine(AbsolutePath.value root, "docs/unicode.md"),
                        "---\ntitle: Unicode\n---\n\n## \u4E2D\u6587\u6807\u9898\n\n## \u5B89\u88C5\n\nSee [it](unicode.md#\u4E2D\u6587\u6807\u9898).\n"
                    )

                    let result = Build.run root Fixture.site

                    let html =
                        File.ReadAllText(
                            Path.Combine(AbsolutePath.value root, "output/unicode/index.html")
                        )

                    assertThat
                        (html.Contains "id=\"\u4E2D\u6587\u6807\u9898\"")
                        (tag "a heading with no ASCII in it still gets a meaningful anchor"
                         >> isTrue)

                    assertThat
                        (html.Contains "id=\"section\"")
                        (tag "rather than a counter that moves when a heading is inserted above it"
                         >> isFalse)

                    assertThat
                        (result.Diagnostics
                         |> List.exists (fun item -> item.Code = "markdown/anchor-missing"))
                        (tag "and a link to it resolves" >> isFalse)
            )

            test (
                "a page decides what goes in its own table of contents",
                fun _ ->
                    let root = Fixture.copyToTemporaryDirectory ()

                    let body = "\n## A version\n\n### A section of it\n\n#### Deeper still\n"

                    File.WriteAllText(
                        Path.Combine(AbsolutePath.value root, "docs/releases.md"),
                        "---\ntitle: Releases\ntoc:\n  from: 2\n  to: 2\n---\n" + body
                    )

                    File.WriteAllText(
                        Path.Combine(AbsolutePath.value root, "docs/usual.md"),
                        "---\ntitle: Usual\n---\n" + body
                    )

                    let result = Build.run root Fixture.site

                    let headings name =
                        result.Pages
                        |> List.find (fun page -> page.Id = $"docs:%s{name}.md")
                        |> _.Headings
                        |> List.map _.Text

                    assertThat
                        (headings "releases")
                        (tag "the front matter is obeyed" >> isEqualTo [ "A version" ])

                    assertThat
                        (headings "usual")
                        (tag "and a page that says nothing gets the markdown plugin's levels"
                         >> isEqualTo
                             [
                                 "A version"
                                 "A section of it"
                             ])
            )

            test (
                "invalid front matter points at the offending line",
                fun _ ->
                    let root = Fixture.copyToTemporaryDirectory ()

                    File.WriteAllText(
                        Path.Combine(AbsolutePath.value root, "docs/invalid.md"),
                        "---\ndescription: no title here\n---\n\nBody.\n"
                    )

                    let result = Build.run root Fixture.site

                    let diagnostic =
                        result.Diagnostics
                        |> List.tryFind (fun item -> item.Code = "nacara/front-matter-invalid")

                    match diagnostic with
                    | None ->
                        assertThat false (tag "a missing required field is reported" >> isTrue)
                    | Some diagnostic ->
                        assertThat
                            (diagnostic.Message.Contains "title")
                            (tag "the message names the field" >> isTrue)

                        // The front matter opens on line 1, so 'description:' is line 2.
                        assertThat
                            (diagnostic.Span |> Option.map _.Line)
                            (tag "and points at the line of the file, not of the yaml"
                             >> isEqualTo (Some 2))
            )

            test (
                "two pages fighting over one url fail the build",
                fun _ ->
                    let root = Fixture.copyToTemporaryDirectory ()

                    File.WriteAllText(
                        Path.Combine(AbsolutePath.value root, "docs/guide/getting-started.markdown"),
                        "---\ntitle: Clash\n---\n\nBody.\n"
                    )

                    let site =
                        Fixture.site
                        |> Site.collection (
                            Fixture.docs |> Collection.source "docs" [ "**/*.markdown" ]
                        )

                    let result = Build.run root site

                    assertThat
                        (result.Diagnostics
                         |> List.exists (fun item -> item.Code = "nacara/duplicate-route"))
                        (tag "a route collision is reported rather than silently overwritten"
                         >> isTrue)
            )

            test (
                "rebuilding writes nothing when nothing changed",
                fun _ ->
                    let root = Fixture.copyToTemporaryDirectory ()
                    let cache = BuildCache()
                    let first = Build.runWith cache root Fixture.site
                    let second = Build.runWith cache root Fixture.site

                    assertThat (first.WrittenFiles > 0) (tag "the first build writes" >> isTrue)
                    assertThat second.WrittenFiles (tag "the second writes nothing" >> isEqualTo 0)

                    assertThat
                        (second.UnchangedFiles > 0)
                        (tag "and reports the files it left alone" >> isTrue)
            )

            test (
                "a rebuilt page says again what it said the first time",
                fun _ ->
                    let root = Fixture.copyToTemporaryDirectory ()

                    File.WriteAllText(
                        Path.Combine(AbsolutePath.value root, "docs/guide/advanced.md"),
                        "---\ntitle: Advanced\n---\n\n```gleam\npub fn main() { 1 }\n```\n"
                    )

                    let cache = BuildCache()
                    let first = Build.runWith cache root Fixture.site
                    let second = Build.runWith cache root Fixture.site

                    let unknown (result: BuildResult) =
                        result.Diagnostics
                        |> List.filter (fun item -> item.Code.EndsWith "unknown-language")

                    assertThat
                        (unknown first |> List.length)
                        (tag "the first build reports the language nobody colours" >> isEqualTo 1)

                    assertThat
                        (second.WrittenFiles)
                        (tag "the second build renders from cache" >> isEqualTo 0)

                    assertThat
                        (unknown second)
                        (tag "and says exactly the same thing" >> isEqualTo (unknown first))
            )

            test (
                "changing the toc range rebuilds the headings",
                fun _ ->
                    let root = Fixture.copyToTemporaryDirectory ()
                    let page = Path.Combine(AbsolutePath.value root, "docs/guide/advanced.md")
                    let body = "\n## Going further\n\n### Three\n\n#### Four\n"

                    let frontMatter (level: int) =
                        $"---\ntitle: Advanced\norder: 2\ntoc:\n  to: %i{level}\n---\n"

                    File.WriteAllText(page, frontMatter 2 + body)

                    let cache = BuildCache()
                    Build.runWith cache root Fixture.site |> ignore

                    File.WriteAllText(page, frontMatter 4 + body)

                    let result = Build.runWith cache root Fixture.site
                    let html = outputText root "guide/advanced/index.html"

                    assertThat result.WrittenFiles (tag "the page is written again" >> isEqualTo 1)

                    assertThat
                        (html.Contains "href=\"#four\"")
                        (tag "and the toc lists the deeper heading" >> isTrue)
            )

            test (
                "rebuilding only writes the pages that changed",
                fun _ ->
                    let root = Fixture.copyToTemporaryDirectory ()
                    let cache = BuildCache()
                    Build.runWith cache root Fixture.site |> ignore

                    let page = Path.Combine(AbsolutePath.value root, "docs/guide/advanced.md")
                    File.WriteAllText(page, File.ReadAllText(page) + "\n\nOne more paragraph.\n")

                    let result = Build.runWith cache root Fixture.site

                    assertThat
                        result.WrittenFiles
                        (tag "only the edited page is written again" >> isEqualTo 1)
            )

            test (
                "preserved paths survive pruning",
                fun _ ->
                    let root = Fixture.copyToTemporaryDirectory ()

                    let plugin =
                        { new IPlugin with
                            member _.Name = "preserving"

                            member _.Configure registry =
                                registry
                                |> Registry.preserve "generated"
                                |> Registry.onBuildComplete (fun context ->
                                    let directory =
                                        Path.Combine(
                                            AbsolutePath.value context.OutputDirectory,
                                            "generated"
                                        )

                                    Directory.CreateDirectory directory |> ignore

                                    File.WriteAllText(
                                        Path.Combine(directory, "index.bin"),
                                        "payload"
                                    )
                                )
                        }

                    let site = Fixture.site |> Site.plugin plugin
                    let cache = BuildCache()
                    Build.runWith cache root site |> ignore
                    let result = Build.runWith cache root site

                    assertThat
                        (File.Exists(
                            Path.Combine(AbsolutePath.value root, "output/generated/index.bin")
                        ))
                        (tag "a preserved file survives the next build" >> isTrue)

                    assertThat
                        result.PrunedFiles
                        (tag "and is not counted as pruned" >> isEqualTo 0)
            )

            test (
                "clean takes the cache with the output",
                fun _ ->
                    let root = Fixture.copyToTemporaryDirectory ()

                    Build.runWith (BuildCache()) root Fixture.site |> ignore

                    let entry = ProjectCache.directory root "bundles" "abcd1234"
                    File.WriteAllText(Path.Combine(AbsolutePath.value entry, "bundle.js"), "")

                    Build.clean root Fixture.site

                    assertThat
                        (Directory.Exists(Path.Combine(AbsolutePath.value root, "output")))
                        (tag "the output is gone" >> isFalse)

                    assertThat
                        (Directory.Exists(
                            Path.Combine(
                                AbsolutePath.value root,
                                ProjectCache.PROJECT_CACHE_DIR_NAME
                            )
                        ))
                        (tag "and so is what the build worked out" >> isFalse)
            )

            test (
                "deleting a page removes its output",
                fun _ ->
                    let root = Fixture.copyToTemporaryDirectory ()
                    let cache = BuildCache()
                    Build.runWith cache root Fixture.site |> ignore

                    File.Delete(Path.Combine(AbsolutePath.value root, "docs/guide/advanced.md"))
                    let result = Build.runWith cache root Fixture.site

                    assertThat result.PrunedFiles (tag "the orphaned file is pruned" >> isEqualTo 1)

                    assertThat
                        (File.Exists(
                            Path.Combine(
                                AbsolutePath.value root,
                                "output/guide/advanced/index.html"
                            )
                        ))
                        (tag "so a deleted page cannot stay online" >> isFalse)
            )

            test (
                "a stylesheet edited on its own reaches the pages that link it",
                fun _ ->
                    let root = Fixture.copyToTemporaryDirectory ()
                    let stylesheet = Path.Combine(AbsolutePath.value root, "assets/site.css")
                    Directory.CreateDirectory(Path.GetDirectoryName stylesheet) |> ignore
                    File.WriteAllText(stylesheet, "body { color: red }\n")

                    let linkedStylesheet () =
                        let page = outputText root "guide/advanced/index.html"

                        System.Text.RegularExpressions.Regex
                            .Match(page, "href=\"([^\"]+\.css)\"")
                            .Groups[1].Value

                    let cache = BuildCache()
                    Build.runWith cache root linkedSite |> ignore
                    let before = linkedStylesheet ()

                    File.WriteAllText(stylesheet, "body { color: blue }\n")
                    Build.runWith cache root linkedSite |> ignore
                    let after = linkedStylesheet ()

                    assertThat
                        (after = before)
                        (tag "the page links the stylesheet under its new name" >> isFalse)

                    assertThat
                        (File.Exists(
                            Path.Combine(AbsolutePath.value root, "output", after.TrimStart '/')
                        ))
                        (tag "which is one the build wrote, not one it pruned" >> isTrue)
            )

            test (
                "a derived collection is given the pages it names, once they are loaded",
                fun _ ->
                    let root = Fixture.copyToTemporaryDirectory ()

                    let index =
                        Collection.create "docs-index" Fixture.decoder
                        |> Collection.derive
                            "docs-index"
                            [ "docs" ]
                            (fun context ->
                                let titles =
                                    context.Pages
                                    |> List.sortBy _.Title
                                    |> List.map _.Title
                                    |> String.concat ", "

                                [
                                    GeneratedContent.create
                                        "index.md"
                                        $"---\ntitle: Every page\n---\n\n%i{context.Pages.Length} pages: %s{titles}\n"
                                ]
                            )
                        |> Collection.title _.Title
                        |> Collection.routePrefix "list"
                        |> Collection.layout Fixture.layout

                    let result = Build.run root (Fixture.site |> Site.collection index)

                    assertThat
                        (result.Diagnostics
                         |> List.forall (fun diagnostic -> diagnostic.Severity <> Severity.Error))
                        (tag "the build is clean" >> isTrue)

                    let html =
                        File.ReadAllText(
                            Path.Combine(AbsolutePath.value root, "output/list/index.html")
                        )

                    assertThat
                        (html.Contains "3 pages: Advanced, Getting started, Home")
                        (tag "the derived page saw every page of the docs, front matter decoded"
                         >> isTrue)
            )

            test (
                "a derived collection naming no collection fails the build",
                fun _ ->
                    let root = Fixture.copyToTemporaryDirectory ()

                    let index =
                        Collection.create "docs-index" Fixture.decoder
                        |> Collection.derive "docs-index" [ "posts" ] (fun _ -> [])
                        |> Collection.layout Fixture.layout

                    let result = Build.run root (Fixture.site |> Site.collection index)

                    assertThat
                        (result.Diagnostics
                         |> List.exists (fun diagnostic ->
                             diagnostic.Code = "nacara/derived-source-unknown"
                             && diagnostic.Message.Contains "'posts'"
                         ))
                        (tag "the unknown name is reported" >> isTrue)
            )

            test (
                "a file of the site is rendered from the pages and written beside them",
                fun _ ->
                    let root = Fixture.copyToTemporaryDirectory ()

                    let site =
                        Fixture.site
                        |> Site.file
                            "feed.txt"
                            (fun context ->
                                context.Pages
                                |> List.map (fun page -> context.Site.UrlOf page.Route)
                                |> List.sort
                                |> String.concat "\n"
                            )

                    let cache = BuildCache()
                    Build.runWith cache root site |> ignore

                    let path = Path.Combine(AbsolutePath.value root, "output/feed.txt")
                    assertThat (File.Exists path) (tag "the file is written" >> isTrue)

                    assertThat
                        (File.ReadAllText path)
                        (tag "from the routed pages"
                         >> isEqualTo "/\n/guide/advanced/\n/guide/getting-started/")

                    let again = Build.runWith cache root site

                    assertThat
                        (File.Exists path)
                        (tag "and a rebuild keeps it rather than pruning it" >> isTrue)

                    assertThat again.WrittenFiles (tag "without writing it again" >> isEqualTo 0)
            )
        ]
    )
