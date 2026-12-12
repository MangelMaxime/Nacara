export function getEnvironmentVariable(name) {
    return process.env[name];
}
// navigator.hardwareConcurrency is there in browsers, Deno, Bun and Node 21+; .NET never reports fewer than 1
export function processorCount() {
    return (typeof navigator !== "undefined" && navigator.hardwareConcurrency) || 1;
}
