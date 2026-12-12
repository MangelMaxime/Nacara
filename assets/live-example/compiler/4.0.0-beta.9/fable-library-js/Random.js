import { ArgumentNullException_$ctor_Z721C83C5, ArgumentOutOfRangeException_$ctor_Z384F8060 } from "./System.js";
import { int32ToString } from "./Util.js";
import { abs } from "./Int32.js";
import { class_type } from "./Reflection.js";
import { fromFloat64, op_Addition, toInt32_unchecked, toFloat64, compare, fromInt32, op_Subtraction, toInt64_unchecked } from "./BigInt.js";
import { arrayItem, arraySetItem } from "./Array.js";
function checkMaxValue(maxValue) {
    if (maxValue < 0) {
        throw ArgumentOutOfRangeException_$ctor_Z384F8060("maxValue", ("maxValue (\'" + int32ToString(maxValue)) + "\') must be a non-negative value.");
    }
}
function checkMinMaxValue(minValue, maxValue) {
    if (minValue > maxValue) {
        throw ArgumentOutOfRangeException_$ctor_Z384F8060("minValue", "\'minValue\' cannot be greater than maxValue.");
    }
}
function Native_random() {
    return Math.random();
}
function Native_randomNext(minValue, maxValue) {
    checkMinMaxValue(minValue, maxValue);
    return Math.floor(Math.random() * (maxValue - minValue)) + minValue;
}
function Native_randomBytes(buffer) {
    if (buffer == null) {
        throw ArgumentNullException_$ctor_Z721C83C5("buffer");
    }
    for (let i = 0; i < buffer.length; i += 6) {
        // Pick random 48-bit number. Fill buffer in 2 24-bit chunks to avoid bitwise truncation.
        let r = Math.floor(Math.random() * 281474976710656); // Low 24 bits = chunk 1.
        const rhi = Math.floor(r / 16777216); // High 24 bits shifted via division = chunk 2.
        for (let j = 0; j < 6 && i + j < buffer.length; j++) {
            if (j === 3) {
                r = rhi;
            }
            buffer[i + j] = r & 255;
            r >>>= 8;
        }
    }
    ;
}
export class NonSeeded {
    constructor() {
    }
    Next0() {
        return Native_randomNext(0, 2147483647) | 0;
    }
    Next1(maxValue) {
        checkMaxValue(maxValue);
        return Native_randomNext(0, maxValue) | 0;
    }
    Next2(minValue, maxValue) {
        return Native_randomNext(minValue, maxValue) | 0;
    }
    NextDouble() {
        return Native_random();
    }
    NextBytes(buffer) {
        Native_randomBytes(buffer);
    }
}
export function NonSeeded_$reflection() {
    return class_type("Random.NonSeeded", undefined, NonSeeded);
}
export function NonSeeded_$ctor() {
    return new NonSeeded();
}
export class Seeded {
    constructor(seed) {
        this.MBIG = 2147483647;
        this.inext = 0;
        this.inextp = 0;
        this.seedArray = (new Int32Array(56));
        let ii = 0;
        let mj = 0;
        let mk = 0;
        const subtraction = ((seed === -2147483648) ? 2147483647 : abs(seed, 32)) | 0;
        mj = ((161803398 - subtraction) | 0);
        this.seedArray[55] = (mj | 0);
        mk = 1;
        for (let i = 1; i <= 54; i++) {
            ii = ((Math.imul(21, i) % 55) | 0);
            this.seedArray[ii] = (mk | 0);
            mk = ((mj - mk) | 0);
            if (mk < 0) {
                mk = ((mk + this.MBIG) | 0);
            }
            mj = (arrayItem(ii, this.seedArray) | 0);
        }
        for (let k = 1; k <= 4; k++) {
            for (let i_1 = 1; i_1 <= 55; i_1++) {
                this.seedArray[i_1] = ((arrayItem(i_1, this.seedArray) - arrayItem((1 + (((i_1 + 30) | 0) % 55)) | 0, this.seedArray)) | 0);
                if (arrayItem(i_1, this.seedArray) < 0) {
                    this.seedArray[i_1] = ((arrayItem(i_1, this.seedArray) + this.MBIG) | 0);
                }
            }
        }
        this.inext = 0;
        this.inextp = 21;
    }
    Next0() {
        const this$ = this;
        return Seeded__InternalSample(this$) | 0;
    }
    Next1(maxValue) {
        const this$ = this;
        checkMaxValue(maxValue);
        return ~~(Seeded__Sample(this$) * maxValue);
    }
    Next2(minValue, maxValue) {
        const this$ = this;
        checkMinMaxValue(minValue, maxValue);
        const range = toInt64_unchecked(op_Subtraction(toInt64_unchecked(fromInt32(maxValue)), toInt64_unchecked(fromInt32(minValue))));
        return ((compare(range, toInt64_unchecked(fromInt32(2147483647))) <= 0) ? ((~~(Seeded__Sample(this$) * toFloat64(range)) + minValue) | 0) : ~~toInt32_unchecked(toInt64_unchecked(op_Addition(toInt64_unchecked(fromFloat64(Seeded__GetSampleForLargeRange(this$) * toFloat64(range))), toInt64_unchecked(fromInt32(minValue)))))) | 0;
    }
    NextDouble() {
        const this$ = this;
        return Seeded__Sample(this$);
    }
    NextBytes(buffer) {
        const this$ = this;
        if (buffer == null) {
            throw ArgumentNullException_$ctor_Z721C83C5("buffer");
        }
        for (let i = 0; i <= ((buffer.length - 1) | 0); i++) {
            arraySetItem(buffer, i, ~~(Seeded__InternalSample(this$) % ((~~255 + 1) | 0)) & 0xFF);
        }
    }
}
export function Seeded_$reflection() {
    return class_type("Random.Seeded", undefined, Seeded);
}
export function Seeded_$ctor_Z524259A4(seed) {
    return new Seeded(seed);
}
function Seeded__InternalSample(_) {
    let retVal = 0;
    let locINext = _.inext;
    let locINextp = _.inextp;
    locINext = ((locINext + 1) | 0);
    if (locINext >= 56) {
        locINext = 1;
    }
    locINextp = ((locINextp + 1) | 0);
    if (locINextp >= 56) {
        locINextp = 1;
    }
    retVal = ((arrayItem(locINext, _.seedArray) - arrayItem(locINextp, _.seedArray)) | 0);
    if (retVal === _.MBIG) {
        retVal = ((retVal - 1) | 0);
    }
    if (retVal < 0) {
        retVal = ((retVal + _.MBIG) | 0);
    }
    _.seedArray[locINext] = (retVal | 0);
    _.inext = (locINext | 0);
    _.inextp = (locINextp | 0);
    return retVal | 0;
}
export function Seeded__Sample(this$) {
    return Seeded__InternalSample(this$) * (1 / this$.MBIG);
}
export function Seeded__GetSampleForLargeRange(this$) {
    let result = Seeded__InternalSample(this$);
    if ((Seeded__InternalSample(this$) % 2) === 0) {
        result = -result;
    }
    let d = result;
    d = (d + ((2147483647 - 1) | 0));
    d = (d / ((2 * 2147483647) - 1));
    return d;
}
const sharedRandom = NonSeeded_$ctor();
export function nonSeeded() {
    return NonSeeded_$ctor();
}
export function seeded(seed) {
    return Seeded_$ctor_Z524259A4(seed);
}
export function shared() {
    return sharedRandom;
}
