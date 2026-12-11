const ENTITIES = {
    "&apos;": "'",
    "&quot;": '"',
    "&amp;": "&",
    "&lt;": "<",
    "&gt;": ">",
    "&#39;": "'",
};

const decode = (text) => text.replace(/&(?:apos|quot|amp|lt|gt|#39);/g, (m) => ENTITIES[m] ?? m);

const text = (tagged) => (tagged ?? []).map((part) => part.Text).join("");

// XmlDoc is the raw XML of the doc comment, one line per item.
function summary(lines) {
    const xml = (lines ?? []).join("\n");
    const inner = /<summary>([\s\S]*?)<\/summary>/.exec(xml)?.[1] ?? xml;

    return decode(
        inner
            .replace(/<(?:see|paramref|typeparamref)\s+\w+="(?:[A-Z]:)?([^"]*)"\s*\/>/g, "$1")
            .replace(/<[^>]+>/g, ""),
    )
        .split("\n")
        .map((line) => line.trim())
        .filter(Boolean);
}

export function format(tooltips) {
    const signature = [];
    const doc = [];
    const meta = [];

    for (const tooltip of tooltips ?? []) {
        const main = text(tooltip.Signature).trimEnd();
        if (main) signature.push(main);

        for (const mapping of tooltip.TypeMapping ?? []) signature.push(text(mapping).trimEnd());

        if (!doc.length) doc.push(...summary(tooltip.XmlDoc));

        const remarks = text(tooltip.Remarks).trim();
        if (remarks && !meta.includes(remarks)) meta.push(remarks);
    }

    return { signature, doc, meta };
}
