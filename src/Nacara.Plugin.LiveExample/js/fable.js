// The protocol is described in the README of @fable-org/fable-standalone: every message is the JSON of [name, fields].

import { at } from "./paths.js";
import { config, load, target } from "./config.js";

const FAILURES = new Set(["LoadFailed", "CompilerCrashed", "InvalidRequest"]);

const BROWSER_REFS = ["Browser.Dom", "Browser.Blob", "Browser.Event", "Browser.WebStorage"];

let worker = null;
let booting = null;
let language = null;
let lastId = 0;
const waiting = new Map();

export function ask(name, fields = {}) {
    const Id = ++lastId;

    return new Promise((resolve, reject) => {
        waiting.set(Id, { resolve, reject });
        worker.postMessage(JSON.stringify([name, { ...fields, Id }]));
    });
}

function receive(event) {
    if (typeof event.data !== "string" || !event.data) return;

    let message;
    try {
        message = JSON.parse(event.data);
    } catch {
        return;
    }

    const [name, fields] = message;
    const waiter = waiting.get(fields?.Id);
    if (!waiter) return;

    waiting.delete(fields.Id);

    if (FAILURES.has(name)) {
        waiter.reject(new Error(`${name}: ${fields.Message}`));
    } else {
        waiter.resolve({ name, ...fields });
    }
}

// Path is what Fable matches a source file on, not somewhere to fetch from.
function precompiled() {
    const info = config().precompiled;
    if (!info) return null;

    const url = (path) => at(`${config().precompiledAt}/${path}`);

    if (config().verbose) {
        console.debug(
            "[nacara-live] precompiled paths registered with the compiler:",
            info.files.map((file) => file.path),
        );
    }

    return {
        CompilerVersion: info.compilerVersion,
        Files: info.files.map((file) => ({
            Path: file.path,
            RootModule: file.rootModule,
            OutPath: file.outPath ? url(file.outPath) : null,
        })),
        InlineExprHeaders: info.inlineExprHeaders ?? [],
        InlineExprChunkUrls: (info.inlineExprChunks ?? []).map(url),
    };
}

function extraRefs() {
    const info = config().precompiled;
    const suffix = config().assemblySuffix;
    const url = (path) => at(`${config().precompiledAt}/${path}${suffix}`);

    if (!info) return BROWSER_REFS.map((Name) => ({ Name }));

    const references = info.references ?? [];
    const own = new Set(references.map((reference) => reference.name));

    return [
        ...BROWSER_REFS.filter((Name) => !own.has(Name)).map((Name) => ({ Name })),
        ...references.map((reference) => ({ Name: reference.name, Url: url(reference.path) })),
        { Name: "Fable.Precompiled", Url: url(info.assembly) },
    ];
}

export function boot() {
    if (booting) return booting;

    booting = (async () => {
        await load();

        worker = new Worker(at(`${config().compiler}/worker.min.js`)); // classic: it importScripts the compiler
        worker.onmessage = receive;
        language = target().language;

        await ask("CreateChecker", {
            RefsDirUrl: at(config().refs),
            Language: language,
            OtherFSharpOptions: [],
            ExtraRefs: extraRefs(),
            RefsExtraSuffix: config().assemblySuffix,
            PrecompiledInfo: precompiled(),
        });
    })();

    booting.catch(() => {
        worker?.terminate();
        booting = null;
    });

    return booting;
}

// The checker is made for one language, which also sets the FABLE_COMPILER_<LANGUAGE> define.
export async function speak(wanted) {
    if (wanted === language) return;

    await ask("ChangeOptions", { Language: wanted, OtherFSharpOptions: [] });
    language = wanted;
}
