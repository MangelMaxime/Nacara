import { defaultCancellationToken } from "./Async.js";
import { fromContinuations } from "./Async.js";
import { startImmediate } from "./Async.js";
import { OperationCanceledException, protectedCont } from "./AsyncBuilder.js";
import { some } from "./Option.js";
import { ObjectDisposedException_$ctor_Z721C83C5, TimeoutException_$ctor_Z721C83C5 } from "./System.js";
import { Exception } from "./Util.js";
class QueueCell {
    constructor(message) {
        this.value = message;
    }
}
class MailboxQueue {
    add(message) {
        const itCell = new QueueCell(message);
        if (this.firstAndLast) {
            this.firstAndLast[1].next = itCell;
            this.firstAndLast = [this.firstAndLast[0], itCell];
        }
        else {
            this.firstAndLast = [itCell, itCell];
        }
    }
    tryGet() {
        if (this.firstAndLast) {
            const value = this.firstAndLast[0].value;
            if (this.firstAndLast[0].next) {
                this.firstAndLast = [this.firstAndLast[0].next, this.firstAndLast[1]];
            }
            else {
                delete this.firstAndLast;
            }
            // Wrap the value so falsy messages (0, false, "", null, undefined/unit)
            // can be distinguished from an empty queue.
            return { value };
        }
        return void 0;
    }
}
export class MailboxProcessor {
    constructor(body, cancellationToken, isThrowExceptionAfterDisposed = false) {
        this.isDisposed = false;
        this.body = body;
        this.cancellationToken = cancellationToken || defaultCancellationToken;
        this.isThrowExceptionAfterDisposed = isThrowExceptionAfterDisposed;
        this.messages = new MailboxQueue();
    }
    Dispose() {
        this.messages = new MailboxQueue();
        this.isDisposed = true;
    }
}
function __enqueue($this, message) {
    if (!$this.isDisposed) {
        $this.messages.add(message);
    }
    else if ($this.isThrowExceptionAfterDisposed) {
        throw ObjectDisposedException_$ctor_Z721C83C5("Mailbox");
    }
}
function __processEvents($this) {
    if ($this.continuation) {
        const dequeued = $this.messages.tryGet();
        if (dequeued !== void 0) {
            const cont = $this.continuation;
            delete $this.continuation;
            cont(dequeued.value);
        }
    }
}
export function startInstance($this) {
    startImmediate($this.body($this), $this.cancellationToken);
}
// Waits for the next message; an omitted or negative timeout waits forever, like Timeout.Infinite
function receiveWithin($this, timeout, onMessage, onTimeout) {
    return protectedCont((ctx) => {
        if ($this.continuation) {
            throw new Exception("Receive can only be called once!");
        }
        let tokenId;
        let timeoutId;
        const release = () => {
            if (timeoutId !== undefined) {
                clearTimeout(timeoutId);
            }
            if (tokenId !== undefined) {
                ctx.cancelToken.removeListener(tokenId);
            }
        };
        const continuation = (message) => {
            release();
            ctx.onSuccess(onMessage(message));
        };
        // Gives up the wait so later posts stay queued; false if it already settled
        const detach = () => {
            if ($this.continuation !== continuation) {
                return false;
            }
            delete $this.continuation;
            release();
            return true;
        };
        $this.continuation = continuation;
        tokenId = ctx.cancelToken.addListener(() => {
            if (detach()) {
                ctx.onCancel(new OperationCanceledException());
            }
        });
        if ($this.continuation === continuation) {
            __processEvents($this);
        }
        if ($this.continuation !== continuation || timeout == null || timeout < 0) {
            return;
        }
        if (timeout === 0) {
            detach();
            onTimeout(ctx);
        }
        else {
            timeoutId = setTimeout(() => { if (detach()) {
                onTimeout(ctx);
            } }, timeout);
        }
    });
}
export function receive($this, timeout) {
    return receiveWithin($this, timeout, (message) => message, (ctx) => ctx.onError(TimeoutException_$ctor_Z721C83C5("Mailbox.Receive timed out.")));
}
export function tryReceive($this, timeout) {
    return receiveWithin($this, timeout, (message) => some(message), (ctx) => ctx.onSuccess(undefined));
}
export function post($this, message) {
    __enqueue($this, message);
    __processEvents($this);
}
export function postAndAsyncReply($this, buildMessage) {
    let result;
    // Use an explicit flag because the reply value itself may be undefined
    // (e.g. AsyncReplyChannel<unit>), which must still complete the async.
    let replied = false;
    let continuation;
    function checkCompletion() {
        if (replied && continuation !== void 0) {
            continuation(result);
        }
    }
    const reply = {
        reply: (res) => {
            // .NET AsyncReplyChannel.Reply ignores a second reply
            if (replied) {
                return;
            }
            result = res;
            replied = true;
            checkCompletion();
        },
    };
    __enqueue($this, buildMessage(reply));
    __processEvents($this);
    return fromContinuations((conts) => {
        continuation = conts[0];
        checkCompletion();
    });
}
export function start(body, cancellationToken, isThrowExceptionAfterDisposed = false) {
    const mbox = new MailboxProcessor(body, cancellationToken, isThrowExceptionAfterDisposed);
    startInstance(mbox);
    return mbox;
}
export default MailboxProcessor;
