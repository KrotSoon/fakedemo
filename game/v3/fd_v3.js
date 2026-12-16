"use strict";
{
    // =====================================================================
    //  fd_v3.js  -  FakeDemo + V3 (HLAE mirv-script, loaded by fd_hlae.cfg)
    //  The keys of fake mode and of V3 overlap, so they are never on together:
    //  a demo starts  -> your own binds (fd_unfake), then V3 ('exec v3; fe'), then your HLAE configs (fd_hlae_own)
    //  the demo ends  -> V3 off ('reset' = v3_reset -> fd_unfake), then fake mode ('fake')
    //  fd_v3_off / fd_v3_on: stop / start doing this
    // =====================================================================
    const ID = 'fd_v3';

    const previous = globalThis[ID];
    if (previous !== undefined) {
        for (const c of previous.commands) { try { c.unregister(); } catch (e) { } }
        delete globalThis[ID];
    }
    mirv.events.clientFrameStageNotify.off(ID);

    const msg = (s) => mirv.message('[FakeDemo] ' + s + '\n');
    const run = (s) => {
        try { mirv.exec(s); return true; }
        catch (e) { mirv.warning('[FakeDemo] ' + s + ': ' + e + '\n'); return false; }
    };

    // Preserve ownership and the automatic-switch preference on hot reload.
    const st = {
        on: previous?.st?.on ?? true,
        inDemo: previous?.st?.inDemo ?? false,
        dirty: previous?.st?.dirty ?? previous?.st?.inDemo ?? false,
        waitTick: previous?.st?.waitTick ?? -1,
        retryAt: 0,
        demoPath: previous?.st?.demoPath ?? ""
    };
    const cleanup = () => {
        if (!st.dirty || Date.now() < st.retryAt) return;
        st.retryAt = Date.now() + 1000;
        if (!run('reset; fake')) return;
        st.inDemo = false;
        st.dirty = false;
        st.demoPath = "";
        st.retryAt = 0;
        msg('demo ended: V3 cleanup commands sent');
    };

    mirv.events.clientFrameStageNotify.on(ID, () => {
        const playing = mirv.isPlayingDemo();
        if (!playing) {
            st.waitTick = -1;
            cleanup(); // disabling automatic entry never abandons existing cleanup
            return;
        }
        let path = "";
        try { path = mirv.getDemoFilePath?.() || ""; } catch (_) { } // older HLAE
        if (path && st.demoPath && path !== st.demoPath && st.dirty) {
            if (Date.now() < st.retryAt) return;
            st.retryAt = Date.now() + 1000;
            if (!run('reset')) return; // still on a demo: do not activate Fake mode
            st.inDemo = st.dirty = false;
            st.waitTick = -1;
            st.retryAt = 0;
        }
        if (path) st.demoPath = path;
        if (!st.on || st.inDemo || Date.now() < st.retryAt) return;
        const tick = mirv.getDemoTick();
        if (st.waitTick < 0) { st.waitTick = tick; return; }
        if (tick === st.waitTick) return;
        st.dirty = true; // an exception does not prove that no command got queued
        st.retryAt = Date.now() + 1000;
        if (run('exec fd_unfake; exec v3; fe; exec fd_hlae_own')) {
            st.inDemo = true;
            st.waitTick = -1;
            st.retryAt = 0;
            msg('demo: V3 startup commands sent (fehelp)');
        }
    });

    const commands = [];
    const reg = (name, help, fn) => {
        const c = new AdvancedfxConCommand(() => { try { fn(); } catch (e) { mirv.warning('[FakeDemo] ' + name + ': ' + e + '\n'); } });
        c.register(name, help);
        commands.push(c);
    };
    reg('fd_v3_off', 'FakeDemo: do not switch V3 on in demos', () => { st.on = false; msg('V3 is not switched on in demos (fd_v3_on)'); });
    reg('fd_v3_on', 'FakeDemo: switch V3 on in demos', () => { st.on = true; msg('V3 goes on in demos'); });
    // keep references, otherwise the commands get garbage collected
    globalThis[ID] = { commands, st };
    msg(st.on ? 'V3 goes on by itself in demos' : 'Automatic V3 startup is disabled');
}
