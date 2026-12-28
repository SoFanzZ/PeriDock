// Standalone v1 sample. Its only input is a bounded, synthetic stdin transcript.
// This does not import PeriDock, discover hardware or open a local service.
import assert from "node:assert/strict";

const terminal = new Set(["Disconnected", "Revoked", "Expired", "Failed"]);
const charges = new Set(["Charging", "Discharging", "NotCharging", "Full"]);
const allowed = new Set(["api", "device", "sequence", "state", "percent", "approximate", "charge"]);

function createWidget() {
    let token, previous = 0, closed = false;
    return line => {
        if (closed || Buffer.byteLength(line) > 512) throw new Error("closed or oversized");
        const item = JSON.parse(line);
        if (!item || typeof item !== "object" || Array.isArray(item) || JSON.stringify(item) !== line ||
            Object.keys(item).some(name => !allowed.has(name)) || item.api !== 1 ||
            typeof item.device !== "string" || !/^[a-f0-9]{32}$/.test(item.device) ||
            (token && token !== item.device) || !Number.isSafeInteger(item.sequence) || item.sequence <= previous)
            throw new Error("invalid envelope");
        let label;
        if (item.state === "Available") {
            const level = item.percent;
            if (!Number.isInteger(level) || level < 0 || level > 100 || typeof item.approximate !== "boolean" ||
                (item.approximate && level % 10 !== 0) || ("charge" in item && !charges.has(item.charge)))
                throw new Error("invalid measurement");
            const filled = Math.round(level / 10);
            label = "[" + "#".repeat(filled) + "-".repeat(10 - filled) + "] " +
                (item.approximate ? "~" : "") + level + "%" + (item.charge === "Charging" ? " +" : "");
        } else {
            if ((!terminal.has(item.state) && item.state !== "Unavailable") ||
                "percent" in item || "charge" in item || "approximate" in item)
                throw new Error("invalid withdrawal");
            closed = terminal.has(item.state);
            label = "[          ] " + item.state;
        }
        token = item.device;
        previous = item.sequence;
        return label;
    };
}

function selfTest() {
    const frame = {api: 1, device: "b".repeat(32), sequence: 1, state: "Available", percent: 60, approximate: true};
    const receive = createWidget();
    assert.equal(receive(JSON.stringify(frame)), "[######----] ~60%");
    assert.throws(() => receive(JSON.stringify(frame)));
    for (const extra of [{api: 2}, {device: "a".repeat(32)}, {percent: -1}, {percent: 64},
        {name: "unexpected"}, {charge: "untrusted"}, {state: "Revoked"}])
        assert.throws(() => receive(JSON.stringify({...frame, sequence: 2, ...extra})));
    assert.equal(receive(JSON.stringify({api: 1, device: frame.device, sequence: 2, state: "Revoked"})),
        "[          ] Revoked");
    assert.throws(() => receive(JSON.stringify({...frame, sequence: 3})));
    console.log("Widget reader checks passed.");
}

if (process.argv[2] === "--self-test") selfTest();
else {
    try {
        let bytes = 0;
        const blocks = [];
        for await (const block of process.stdin) {
            bytes += block.length;
            if (bytes > 4096) throw new Error("sample too large");
            blocks.push(block);
        }
        const receive = createWidget();
        const lines = Buffer.concat(blocks).toString("utf8").trimEnd().split(/\r?\n/);
        if (lines.length > 8) throw new Error("too many messages");
        for (const line of lines) console.log("Sample " + receive(line));
    } catch {
        console.error("Widget sample rejected.");
        process.exitCode = 2;
    }
}
