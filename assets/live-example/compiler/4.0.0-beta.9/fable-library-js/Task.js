import { TaskCanceledException } from "./AsyncBuilder.js";
import { ArgumentException_$ctor_Z384F8060, ArgumentNullException_$ctor_Z721C83C5, InvalidOperationException_$ctor_Z721C83C5 } from "./System.js";
export class TaskCompletionSource {
    constructor() {
        this._completed = false;
        this.task = markObserved(new Promise((resolve, reject) => {
            this._resolve = resolve;
            this._reject = reject;
        }));
    }
    trySettle(settle) {
        if (this._completed) {
            return false;
        }
        this._completed = true;
        settle();
        return true;
    }
    settle(settle) {
        if (!this.trySettle(settle)) {
            throw InvalidOperationException_$ctor_Z721C83C5("An attempt was made to transition a task to a final state when it had already completed.");
        }
    }
    SetResult(value) { this.settle(() => this._resolve(value)); }
    TrySetResult(value) { return this.trySettle(() => this._resolve(value)); }
    SetException(error) {
        const exception = nonNull(error, "exception");
        this.settle(() => this._reject(exception));
    }
    TrySetException(error) {
        const exception = nonNull(error, "exception");
        return this.trySettle(() => this._reject(exception));
    }
    SetExceptions(errors) { this.SetException(firstException(errors)); }
    TrySetExceptions(errors) { return this.TrySetException(firstException(errors)); }
    SetCanceled() { this.settle(() => this._reject(new TaskCanceledException())); }
    TrySetCanceled() { return this.trySettle(() => this._reject(new TaskCanceledException())); }
    // Former spelling of SetCanceled
    SetCancelled() { this.SetCanceled(); }
    get_Task() { return this.task; }
}
function nonNull(value, paramName) {
    if (value == null) {
        throw ArgumentNullException_$ctor_Z721C83C5(paramName);
    }
    return value;
}
// Awaiting a task faulted with several exceptions throws the first one on .NET
function firstException(errors) {
    const all = Array.from(nonNull(errors, "exceptions"));
    if (all.length === 0) {
        throw ArgumentException_$ctor_Z384F8060("The exceptions collection was empty.", "exceptions");
    }
    if (all.some((error) => error == null)) {
        throw ArgumentException_$ctor_Z384F8060("The exceptions collection included at least one null element.", "exceptions");
    }
    return all[0];
}
export function fromResult(value) {
    return Promise.resolve(value);
}
// Like .NET, a failed task that nothing awaits is not an error, while awaiters still see the failure
export function markObserved(task) {
    task.then(undefined, () => { });
    return task;
}
// Like .NET, the function runs after the caller continues and not at all if the token is cancelled by then
export function run(f, cancellationToken) {
    return markObserved(Promise.resolve().then(() => {
        if (cancellationToken?.isCancelled) {
            throw new TaskCanceledException();
        }
        return f();
    }));
}
export function zero() {
    return Promise.resolve();
}
// Like .NET, -1 waits until the token is cancelled
export function delay(millisecondsDelay, cancellationToken) {
    return markObserved(new Promise((resolve, reject) => {
        if (cancellationToken?.isCancelled) {
            reject(new TaskCanceledException());
            return;
        }
        let tokenId;
        const timeoutId = millisecondsDelay === -1 ? undefined : setTimeout(() => {
            if (tokenId !== undefined) {
                cancellationToken.removeListener(tokenId);
            }
            resolve();
        }, millisecondsDelay);
        if (cancellationToken != null) {
            tokenId = cancellationToken.addListener(() => {
                clearTimeout(timeoutId);
                reject(new TaskCanceledException());
            });
        }
    }));
}
// Task<T> = Promise<T> in JS/TS. GetAwaiter/GetResult return the Promise itself;
// callers should use Async.AwaitTask to extract the value in an async context.
export function getAwaiter(t) {
    return t;
}
export function getResult(t) {
    return t;
}
