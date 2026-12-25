using LyricOverlay.Lyrics;
using LyricOverlay.Services;
using Microsoft.Web.WebView2.Core;

/// <summary>
/// Development check started with --test. It runs the real window with its own profile inside the
/// current folder, never controls playback, and writes result.txt plus screenshots there.
/// </summary>
sealed partial class Player {
    async Task Verify() {
        var report = new List<string>();
        void Check(string name, bool ok, object? detail = null) => report.Add($"{(ok ? "OK  " : "FAIL")} {name}{(detail == null ? "" : " · " + detail)}");
        async Task<string> Js(string code) => await web.ExecuteScriptAsync(code);
        async Task Shot(string name) { using var f = File.Create(name + ".png"); await web.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, f); }
        async Task<bool> Until(Func<Task<bool>> test, int seconds = 15) { for (int i = 0; i < seconds * 5; i++) { if (await test()) return true; await Task.Delay(200); } return false; }
        async Task<bool> Is(string code, int seconds = 15) => await Until(async () => await Js("Boolean(" + code + ")") == "true", seconds);
        try {
            await Task.Delay(700); await Poll();
            Check("sesión multimedia de Windows", manager != null, active != null ? "con reproductor" : "sin reproductor");
            if (active != null) { await Task.Delay(1500); await Poll(); Check("medidor de audio", true, meter.Matches + " sesiones"); }

            async Task<TimeSpan> Play(PlaybackSnapshot s) {
                Advance(); key = "test"; active = null; ResetArt();
                Send(new { track = true, changed = true, title = s.Title, artist = s.Artist, playing = true, position = s.Position.TotalSeconds, duration = s.Duration.TotalSeconds, source = "Prueba", rate = 1 });
                var start = Environment.TickCount64;
                _ = Lookup(s, generation);
                await Until(() => Task.FromResult(shown != null), 20);
                return TimeSpan.FromMilliseconds(Environment.TickCount64 - start);
            }
            var yellow = new PlaybackSnapshot("Yellow", "Coldplay", "Parachutes", TimeSpan.FromSeconds(40), TimeSpan.FromSeconds(267), true, "Prueba");
            var first = await Play(yellow);
            Check("letra desde LRCLIB", shown != null, $"{first.TotalMilliseconds:0} ms, por palabra={shown?.WordTimings != null}");
            var again = await Play(yellow);
            Check("letra guardada en el equipo", shown != null && again.TotalMilliseconds < 400, $"{again.TotalMilliseconds:0} ms");
            Check("la interfaz recibe la letra", await Is("lines.length>10&&ln.children.length>0"));

            await Command("songDelay:7"); await Play(yellow);
            Check("ajuste por canción recordado", await Is("lag()===.7"));
            await Command("songDelay:0"); await Play(yellow);

            await Js("openVersions()");
            Check("lista de versiones", await Is("document.querySelectorAll('#versionList button').length>1"), await Js("document.querySelectorAll('#versionList button').length"));
            await Shot("versiones");
            var other = options.Values.First(o => o.Id != shown!.Id);
            await Js("$('versions').close()"); await Command("pick:" + other.Id);
            Check("elegir otra versión", shown!.Id == other.Id && entry.Choice == LyricsChoice.Manual);
            await Play(yellow);
            Check("versión elegida recordada", shown!.Id == other.Id);
            await Command("pick:none"); Check("ocultar letra", await Is("lines.length===0"));
            await Command("pick:auto"); Check("volver a automática", shown != null && entry.Choice == LyricsChoice.Auto);
            await Command("lrc:" + System.Text.Json.JsonSerializer.Serialize(new { data = Convert.ToBase64String(System.Text.Encoding.Latin1.GetBytes("[00:40.00]corazón")), duration = 0 }));
            Check("archivo LRC antiguo", await Is("lines.length===1&&lines[0][1]==='corazón'"));
            await Command("pick:auto");

            prefs = new int[18]; prefs[6] = 0; prefs[P.Translate] = 1; prefs[P.Language] = 1;
            await Translate(generation);
            Check("traducción", await Is("translation.some(Boolean)"), await Js("translation.filter(Boolean).length+' de '+lines.length"));
            await Js("selectTheme(0,false)"); await Task.Delay(1500); await Shot("cristal");
            foreach (var (name, id) in new[] { ("cartel", 1), ("tunel", 2), ("vinilo", 4), ("cosmo", 6), ("cine", 7), ("neon", 9), ("aurora", 10), ("lluvia", 11), ("mercurio", 12), ("caleidoscopio", 13) }) {
                await Js($"selectTheme({id},false)"); await Task.Delay(1500); await Shot(name);
                {
                    Check("tema " + name, await Is("mainStage.works&&document.body.classList.contains('lit')", 5));
                    await Js("window.fps=0;(async()=>{let n=0,t=performance.now(),end=t+1200;await new Promise(done=>{const step=now=>{n++;now<end?requestAnimationFrame(step):done()};requestAnimationFrame(step)});window.fps=Math.round(n/(performance.now()-t)*1000)})()");
                    await Is("window.fps>0", 6); report.Add($"     fotogramas por segundo en {name}: {await Js("window.fps")}");
                }
            }
            await Js("document.querySelector('#letters [data-text=\"0\"]').click()"); await Task.Delay(900);
            Check("sin letra desde la barra", await Is("artOnly&&document.body.classList.contains('interlude')&&$('withoutText').getAttribute('aria-pressed')==='true'")); await Shot("sin-letra");
            await Js("document.querySelector('#letters [data-text=\"1\"]').click()"); Check("con letra desde la barra", await Is("!artOnly"));
            await Js("$('gallery').showModal()"); await Task.Delay(1200); await Shot("temas"); await Js("$('gallery').close()");
            Send(new { track = true, changed = true, dj = true, title = "DJ", artist = "DJ Livi", playing = true, position = 1, duration = 20, source = "Spotify", rate = 1 }); await Task.Delay(1800);
            Check("escena del DJ, en azul", await Is("prevMode===20&&$('restTitle').textContent==='DJ Livi'&&pal.every(isBlue)"), await Js("pal.join(' ')")); await Shot("dj");
            await Play(yellow); await Task.Delay(700); Check("vuelve la canción después del DJ", await Is("!djOn&&prevMode===13&&lines.length>1"), await Js("[djOn,prevMode,lines.length,document.hidden,theme,connected,remote,Math.round(performance.now()-frameLast)].join(' ')"));
            Send(new { eco = true }); await Task.Delay(400);
            Check("modo ahorro", await Is("eco&&document.body.classList.contains('eco')")); await Shot("ahorro"); Send(new { eco = false });

            await Js("$('panel').showModal();showUpdate('')");
            Check("aviso visible sobre un panel", await Is("$('notice').matches(':popover-open')")); await Js("$('panel').close();selectTheme(6,false)");
            async Task<double> Load() {
                await Task.Delay(900);
                double Used() => web.CoreWebView2.Environment.GetProcessInfos().Sum(p => { try { using var x = System.Diagnostics.Process.GetProcessById(p.ProcessId); return x.TotalProcessorTime.TotalMilliseconds; } catch { return 0; } });
                var (cpu, at) = (Used(), Environment.TickCount64); await Task.Delay(4000);
                return (Used() - cpu) / (Environment.TickCount64 - at) * 100;
            }
            double normal = 0, saver = 0;
            // Alternate, so that other programs weigh the same on both.
            for (int round = 0; round < 2; round++) { normal += await Load() / 2; Send(new { eco = true }); saver += await Load() / 2; Send(new { eco = false }); }
            Check("consumo de Cosmo, % de un núcleo", saver < normal, $"normal {normal:0}, ahorro {saver:0}");

            prefs[P.MiniOpacity] = 60; await Command("mini"); await Task.Delay(500);
            Check("ventana flotante", compact && TopMost && Math.Abs(Opacity - .6) < .01, Bounds);
            Bounds = new Rectangle(Bounds.X + 40, Bounds.Y - 60, 640, 190); var placed = Bounds;
            await Task.Delay(500); await Shot("flotante");
            await Command("mini"); await Task.Delay(300); Check("vuelve a la ventana normal", !compact && Opacity == 1);
            await Command("mini"); await Task.Delay(300); Check("posición flotante recordada", Bounds == placed, Bounds); await Command("mini");

            await Js("storage.set('lang',2);setLanguage();updateMode();$('panel').showModal()"); await Task.Delay(400);
            Check("inglés", await Is("$('settings').title==='Customize'&&$('themes').textContent.trim()==='Themes'")); await Shot("ajustes-en"); await Js("$('panel').close()");

            try { Check("consulta de versiones en GitHub", true, (await new Updater().CheckAsync(AppInfo.Number))?.ToString() ?? "al día"); }
            catch (Exception e) { Check("consulta de versiones en GitHub", false, e.Message); }
            Check("errores de la interfaz", await Js("window.err||null") == "null", await Js("window.err||null"));

            var before = web;
            _ = web.CoreWebView2.CallDevToolsProtocolMethodAsync("Page.crash", "{}").ContinueWith(t => _ = t.Exception);
            Check("recuperación tras cerrarse la vista", await Until(() => Task.FromResult(web != before && ready), 20));
            clock.Stop();
        } catch (Exception e) { Check("prueba completa", false, e); }
        File.WriteAllLines("result.txt", report);
        Quit();
    }
}
