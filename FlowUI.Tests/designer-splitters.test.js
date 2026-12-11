const test = require("node:test");
const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const vm = require("node:vm");

const source = fs.readFileSync(path.join(__dirname, "..", "FlowUI", "wwwroot", "js", "studio.js"), "utf8");
const context = { window: {}, localStorage: { getItem: () => null } };
vm.runInNewContext(source, context);

function createWorkspace(width = 1200) {
    const values = {};
    const workspace = {
        clientWidth: width,
        style: { setProperty: (name, value) => { values[name] = parseFloat(value); } }
    };
    const panel = (name, initial) => ({
        getBoundingClientRect: () => ({ width: values[name] === undefined
            ? Math.min(initial, workspace.clientWidth * (name === "--designer-left" ? 0.25 : 0.35))
            : workspace.clientWidth * values[name] / 100 })
    });
    workspace.firstElementChild = panel("--designer-left", 295);
    workspace.lastElementChild = panel("--designer-right", 430);
    const splitter = side => ({
        dataset: { side }, offsetWidth: 8, attributes: {}, handlers: {},
        setAttribute(name, value) { this.attributes[name] = value; },
        addEventListener(name, handler) { this.handlers[name] = handler; },
        setPointerCapture(id) { this.pointerId = id; },
        fire(name, event = {}) { this.handlers[name]({ preventDefault() {}, ...event }); }
    });
    const splitters = [splitter("left"), splitter("right")];
    workspace.querySelectorAll = () => splitters;
    context.window.flowStudio.initializeDesignerSplitters(workspace);
    return { workspace, splitters };
}

function width(panel) { return Math.round(panel.getBoundingClientRect().width * 10000) / 10000; }

test("dragging either divider resizes its panel and respects limits", () => {
    const { workspace, splitters: [left, right] } = createWorkspace();
    left.fire("pointerdown", { isPrimary: true, button: 0, pointerId: 1, clientX: 295 });
    left.fire("pointermove", { pointerId: 1, clientX: 395 });
    assert.equal(width(workspace.firstElementChild), 395);
    left.fire("pointermove", { pointerId: 2, clientX: 0 });
    assert.equal(width(workspace.firstElementChild), 395);
    left.fire("pointermove", { pointerId: 1, clientX: -1000 });
    assert.equal(width(workspace.firstElementChild), 120);
    left.fire("lostpointercapture");
    left.fire("pointermove", { pointerId: 1, clientX: 500 });
    assert.equal(width(workspace.firstElementChild), 120);

    right.fire("pointerdown", { isPrimary: true, button: 0, pointerId: 3, clientX: 800 });
    right.fire("pointermove", { pointerId: 3, clientX: -1000 });
    assert.equal(width(workspace.lastElementChild), 824);
    assert.equal(right.attributes["aria-valuenow"], "69");
    assert.equal(right.attributes["aria-valuetext"], "824 pixels");
});

test("keyboard resizing follows divider direction and maintains proportions on viewport resize", () => {
    const { workspace, splitters: [left, right] } = createWorkspace();
    left.fire("keydown", { key: "ArrowRight" });
    assert.equal(width(workspace.firstElementChild), 305);
    right.fire("keydown", { key: "ArrowLeft", shiftKey: true });
    assert.equal(width(workspace.lastElementChild), 470);
    right.fire("keydown", { key: "ArrowRight" });
    assert.equal(width(workspace.lastElementChild), 460);
    workspace.clientWidth = 600;
    assert.equal(width(workspace.firstElementChild), 152.5);
    assert.equal(width(workspace.lastElementChild), 230);
    right.fire("focus");
    assert.equal(right.attributes["aria-valuetext"], "230 pixels");
});
