using System;

namespace RunSe
{
    // Deterministic state transitions only. No process detection, timers or desktop access.
    internal static class LinkTests
    {
        private static void Step(LinkState state, bool enabled, bool wechatRunning,
                                 bool expectedActive, string scenario)
        {
            bool before = state.Active;
            bool changed = state.Tick(enabled, wechatRunning);
            if (state.Active != expectedActive)
                throw new InvalidOperationException("LinkState.Active: " + scenario);
            if (changed != (before != expectedActive))
                throw new InvalidOperationException("LinkState.Tick change flag: " + scenario);
        }

        internal static void Run()
        {
            var linked = new LinkState();
            if (linked.Active) throw new InvalidOperationException("LinkState must start inactive");
            Step(linked, true, false, false, "cold start without WeChat");
            Step(linked, true, false, false, "still waiting");
            Step(linked, true, true, true, "start on first observation");
            Step(linked, true, true, true, "no repeated activation");
            Step(linked, true, false, true, "one missed observation");
            Step(linked, true, true, true, "recovery clears first miss");
            Step(linked, true, false, true, "nonconsecutive misses cannot stop");
            Step(linked, true, false, false, "two consecutive misses stop");
            Step(linked, true, false, false, "no repeated deactivation");
            Step(linked, true, true, true, "restart after exit");
            Step(linked, true, false, true, "fresh grace period after restart");
            Step(linked, true, false, false, "second exit");

            var manual = new LinkState();
            Step(manual, false, false, true, "manual start without WeChat");
            Step(manual, false, false, true, "manual mode stays active");
            Step(manual, false, true, true, "manual mode ignores WeChat start");
            Step(manual, false, false, true, "manual mode ignores WeChat exit");
            Step(manual, false, false, true, "manual mode has no exit timer");
            Step(manual, true, false, true, "first linked miss after enabling");
            Step(manual, true, false, false, "second linked miss after enabling");
            Step(manual, false, false, true, "disabling link activates immediately");
            Step(manual, true, true, true, "enable while WeChat runs");
            Step(manual, true, false, true, "miss before settings change");
            Step(manual, false, false, true, "manual mode cancels pending stop");
            Step(manual, true, false, true, "ignore misses from previous mode");
            Step(manual, true, false, false, "new linked grace period ends");
        }
    }
}
