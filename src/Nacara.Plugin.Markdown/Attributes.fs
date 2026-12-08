namespace Nacara.Plugins.Internal

open System
open Markdig
open Markdig.Extensions.GenericAttributes
open Markdig.Helpers
open Markdig.Parsers
open Markdig.Renderers

module internal Braces =

    let isEmpty (text: string) (start: int) (last: int) =
        let rec closes index =
            index <= last
            && (text[index] = '}' || (Char.IsWhiteSpace text[index] && closes (index + 1)))

        closes (start + 1)

    let private runLength (text: string) (start: int) (last: int) =
        let rec count index =
            if index <= last && text[index] = '`' then
                count (index + 1)
            else
                index - start

        count start

    /// <summary>The index after the code span opened at <c>start</c>, when something closes it.</summary>
    let private afterCodeSpan (text: string) (start: int) (length: int) (last: int) =
        let rec search index =
            if index > last then
                None
            else
                match runLength text index last with
                | 0 -> search (index + 1)
                | run when run = length -> Some(index + run)
                | run -> search (index + run)

        search (start + length)

    /// <summary>The braces that can open attributes: not escaped, not in a code span, not empty.</summary>
    let candidates (text: string) (start: int) (last: int) =
        let rec collect index found =
            if index > last then
                List.rev found
            else
                match text[index] with
                | '\\' -> collect (index + 2) found
                | '`' ->
                    let length = runLength text index last

                    let next =
                        afterCodeSpan text index length last |> Option.defaultValue (index + length)

                    collect next found
                | '{' when not (isEmpty text index last) -> collect (index + 1) (index :: found)
                | _ -> collect (index + 1) found

        collect start []

type internal NacaraAttributesParser() =
    inherit GenericAttributesParser()

    override _.Match(processor: InlineProcessor, slice: byref<StringSlice>) =
        if Braces.isEmpty slice.Text slice.Start slice.End then
            false
        else
            base.Match(processor, &slice)

/// <summary>Markdig's generic attributes, leaving alone the braces that are text.</summary>
type internal NacaraAttributesExtension() =
    inherit GenericAttributesExtension()

    static let headingAttributes (parse: TryParseAttributesDelegate) =
        TryParseAttributesDelegate(fun processor line block ->
            let mutable remaining = Braces.candidates line.Text line.Start line.End
            let mutable parsed = false

            while not parsed && not remaining.IsEmpty do
                let mutable attributes = line
                attributes.Start <- remaining.Head
                remaining <- remaining.Tail

                if parse.Invoke(processor, &attributes, block) then
                    line.End <- attributes.End
                    parsed <- true

            parsed
        )

    interface IMarkdownExtension with
        member this.Setup(pipeline: MarkdownPipelineBuilder) =
            pipeline.InlineParsers.Insert(0, NacaraAttributesParser())
            this.Setup pipeline

            match pipeline.BlockParsers.Find<HeadingBlockParser>() with
            | null -> ()
            | parser -> parser.TryParseAttributes <- headingAttributes parser.TryParseAttributes

        member this.Setup(pipeline: MarkdownPipeline, renderer: IMarkdownRenderer) =
            this.Setup(pipeline, renderer)
