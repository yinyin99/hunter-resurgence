using System.Diagnostics;

namespace Resurgence.Tests.WebTests;

/// <summary>shell.js's <c>panZoom</c> runs in the browser, where bUnit does not reach it (a missing declaration there throws on the first drag, wheel or key and breaks every zoomable map): the script runs under Node with a stand-in map and its handlers are called.</summary>
public sealed class PanZoomScriptTests
{
    const string Harness = """
        const noop = () => { };
        globalThis.window = { scrollTo: noop, scrollY: 0 };
        globalThis.history = { pushState: noop, replaceState: noop };
        globalThis.location = { href: 'http://x/' };
        globalThis.ResizeObserver = class { observe() { } };
        globalThis.addEventListener = noop;
        globalThis.document = { documentElement: {}, addEventListener: noop, activeElement: null };
        const { panZoom } = await import(process.argv[2]);

        const on = {};
        const plane = { style: { setProperty: (name, value) => { plane.style[name] = value; } }, offsetWidth: 1600, offsetHeight: 1600 };  // laid out at the scale 2 of the drag below: not the map's 800, so a drag measured on the plane's own size is caught
        const map = {
            dataset: { s: '1', x: '0', y: '0', r: '1', m: '8', w: process.argv[3], c: '10,-10' },
            classList: { add: noop, remove: noop },
            querySelector: () => plane,
            addEventListener: (type, fn) => { on[type] = fn; },
            getBoundingClientRect: () => ({ left: 0, top: 0, width: 800, height: 800 }),
            setPointerCapture: noop,
        };
        const calls = [];
        panZoom(map, { invokeMethodAsync: (name, ...args) => { calls.push([name, ...args]); return Promise.resolve(); } });
        const target = { closest: () => null };
        const out = {};

        // a drag of the picture at x1 stays inside it; at x2 it moves the plane
        map.dataset.s = '2';
        on.pointerdown({ isPrimary: true, button: 0, pointerId: 1, clientX: 400, clientY: 400, target });
        on.pointermove({ pointerId: 1, clientX: 440, clientY: 400 });
        on.pointerup({ pointerId: 1 });
        out.drag = plane.style['--s'] + ',' + plane.style['--x'] + ',' + plane.style['--y'];
        map.dataset.s = '1'; map.dataset.x = '0'; map.dataset.y = '0';

        on.keydown({ key: '+', preventDefault: noop });
        out.keyIn = map.dataset.s;
        out.keyInAt = (+map.dataset.x).toFixed(2) + ',' + (+map.dataset.y).toFixed(2); // a step in from outside the reserve moves the view toward it (c) as well
        on.keydown({ key: '-', preventDefault: noop });
        on.keydown({ key: '-', preventDefault: noop });
        out.keyOut = map.dataset.s;
        // from the end of the range two steps out: .5 each, or x1.5 with a world view, which stops at the reserve's scale (w)
        map.dataset.s = '8';
        on.keydown({ key: '-', preventDefault: noop });
        on.keydown({ key: '-', preventDefault: noop });
        out.steps = +(+map.dataset.s).toFixed(4);
        out.css = plane.style['--s']; // the scale the css keeps the markers' screen size by
        map.dataset.s = '1'; map.dataset.x = '0'; map.dataset.y = '0';
        on.wheel({ preventDefault: noop, deltaY: -20000, deltaMode: 0, clientX: 400, clientY: 400 });
        out.wheelMax = +map.dataset.s;
        on.wheel({ preventDefault: noop, deltaY: 20000, deltaMode: 0, clientX: 400, clientY: 400 });
        out.wheelMin = +map.dataset.s;
        on.click({ stopPropagation: noop, preventDefault: noop });
        out.calls = calls.map(c => c.join(':')).join(',');
        console.log(JSON.stringify(out));
        """;

    static string Run(string world)
    {
        var script = Path.Combine(Path.GetTempPath(), $"panzoom-{Guid.NewGuid():N}.mjs");
        File.WriteAllText(script, Harness);
        try
        {
            var shell = new Uri(Repo.Path("src", "Ui", "wwwroot", "shell.js")).AbsoluteUri;
            using var node = Process.Start(new ProcessStartInfo("node", [script, shell, world]) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false })!;
            var output = node.StandardOutput.ReadToEndAsync();
            var error = node.StandardError.ReadToEndAsync();
            Assert.True(node.WaitForExit(30_000), "node did not end");
            Assert.True(node.ExitCode == 0, error.GetAwaiter().GetResult());
            return output.GetAwaiter().GetResult();
        }
        finally { File.Delete(script); }
    }

    // the drag, the keys, the wheel and a click that ends a drag all run without a throw; a map with a world view steps its keys by x1.5 and stops at the reserve's scale, a map without one by .5
    [Fact]
    public void TheGesturesRunAndAMapWithAWorldViewStepsByAFactorAndStopsAtTheReserve()
    {
        var plain = Run("");
        Assert.Contains("\"drag\":\"2,2.5%,0%\"", plain);  // 40 px of an 800 px plane at the scale 2 is 2.5 % of the plane
        Assert.Contains("\"keyIn\":1.5", plain);
        Assert.Contains("\"steps\":7,", plain);
        Assert.Contains("\"keyInAt\":\"0.00,0.00\"", plain);  // no world view: no place to move to
        Assert.Contains("\"wheelMax\":8,\"wheelMin\":1", plain);  // the wheel reaches both ends of the range

        var world = Run("4");
        Assert.Contains("\"keyIn\":1.5", world);
        Assert.Contains("\"steps\":4,\"css\":4", world);
        Assert.Contains("\"keyInAt\":\"2.92,-2.92\"", world);  // 1.5 of 1 -> 4 is 29.25 % of the way (log scale) toward (10, -10)
        Assert.Contains("\"wheelMax\":8,\"wheelMin\":1", world);
    }
}
