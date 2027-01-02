using System;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace BoonOverlay
{
    // Manage visibility and display timing. Watcher requests the recommendations.
    internal sealed class OverlayController
    {
        readonly Watcher watcher;
        readonly OverlayWindow overlay;
        readonly DispatcherTimer timer = new DispatcherTimer(), hover = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
        Rectangle cardWindow;
        System.Drawing.Point cursor;
        bool hexCards, mouse;
        bool visible = true, greeted, wasRun, busy, swapShown;
        int misses;
        string shown = "", kit = "", planned = "", footer = "";
        DateTime doorSave, planSave, planUntil;
        internal bool Pinned => overlay.PlanOpen && planUntil == DateTime.MaxValue;

        internal OverlayController(Watcher watcher, OverlayWindow overlay)
        {
            this.watcher = watcher;
            this.overlay = overlay;
        }

        internal void Start(Action<string> showError)
        {
            timer.Interval = TimeSpan.FromMilliseconds(200);
            timer.Tick += async (s, e) =>
            {
                if (busy) return;
                busy = true;
                try { await Refresh(); }
                catch (Exception ex)
                {
                    watcher.Log(L.Get("app.error") + ex.Message);
                    showError(ex.Message);
                    ClearAdvice();
                }
                finally { busy = false; }
            };
            timer.Start();
            hover.Tick += (s, e) => FadeUnderCursor();
            hover.Start();
        }

        // The game's tooltips open where the advice is drawn, so fade the advice while the mouse is on a card.
        // Wait for the mouse to move first: a cursor left on a card, or a controller, must not hide the advice.
        void FadeUnderCursor()
        {
            if (shown == "") return;
            var now = Native.Cursor();
            if (Math.Abs(now.X - cursor.X) + Math.Abs(now.Y - cursor.Y) > 12) mouse = true;
            now.Offset(-cardWindow.X, -cardWindow.Y);
            overlay.Fade(mouse && CardReader.OverCard(cardWindow.Size, now, hexCards));
        }

        async Task Refresh()
        {
            var game = visible ? Watcher.GameWindow() : IntPtr.Zero;
            bool front = game != IntPtr.Zero && (Watcher.TestProcess != "" || Native.GetForegroundWindow() == game);
            timer.Interval = TimeSpan.FromMilliseconds(front ? 200 : 700);
            if (!front)
            {
                ClearKeepsake();
                HideSwap();
                // Losing focus for a moment must not close a panel the player opened. Hide it until the game is back.
                if (Pinned && visible && game != IntPtr.Zero) overlay.HidePlan(true);
                else ClosePlan("focus");
                if (shown != "") ClearAdvice();
                return;
            }

            var area = Native.ClientArea(game);
            overlay.Follow(area);
            overlay.HidePlan(false);
            if (!greeted)
            {
                greeted = true;
                overlay.Place(area);
                overlay.Notice(L.Get("app.on"), L.Get("app.beside"), 8);
                watcher.Log(L.Get("log.window") + area);
            }

            var (frame, plan, choosing) = await Task.Run(() => watcher.ReadScreen(area));
            if (!visible) return;
            UpdateKeepsake(area, plan, choosing);
            // After a Guardian the next keepsake matters more than the automatic build plan.
            UpdatePlan(area, plan, frame == null && !choosing && !SwapsKeepsake(plan));
            if (frame != null) HideSwap();
            else if (!choosing) ShowExit(area, plan);
            ShowAdvice(frame);
        }

        void ClearAdvice()
        {
            overlay.Clear();
            shown = "";
        }

        void ShowAdvice(Frame frame)
        {
            if (frame == null)
            {
                // Allow one missed reading to avoid flicker.
                if (shown != "" && ++misses >= 2) ClearAdvice();
                return;
            }
            if (Pinned) return;
            ClosePlan("cards");
            misses = 0;
            if (frame.Key == shown) return;
            overlay.Place(frame.Window);
            if (shown == "") { cursor = Native.Cursor(); mouse = false; overlay.Fade(false); }
            cardWindow = frame.Window;
            hexCards = frame.Hex;
            overlay.Draw(frame.Advice, frame.Note, frame.Hex);
            shown = frame.Key;
        }

        internal bool ToggleAdvice()
        {
            visible = !visible;
            HideSwap();
            ClearAdvice();
            ClosePlan("F8");
            var game = Watcher.GameWindow();
            if (game != IntPtr.Zero)
            {
                overlay.Place(Native.ClientArea(game));
                overlay.Notice(visible ? L.Get("app.on") : L.Get("app.off"),
                    visible ? L.Get("app.beside") : "", 3);
            }
            return visible;
        }

        internal void TogglePlan()
        {
            if (Pinned) { ClosePlan("F9"); return; }
            var game = Watcher.GameWindow();
            if (game == IntPtr.Zero) return;
            PlanView plan = null;
            try { plan = watcher.Plan(SaveReader.DefaultFolder); }
            catch (Exception ex) { watcher.Log(L.Get("app.error") + ex.Message); }
            overlay.Place(Native.ClientArea(game));
            if (plan == null) { overlay.Notice(L.Get("app.plan"), L.Get("app.unknown"), 3); return; }
            shown = "";
            overlay.ClearNotice();
            OpenPlan(plan, true);
        }

        void ClosePlan(string reason)
        {
            if (!overlay.PlanOpen) return;
            overlay.ClosePlan();
            watcher.Log(L.Format("log.planClosed", reason));
        }

        internal void OpenPlan(PlanView plan, bool pin)
        {
            watcher.Log(L.Format("log.planOpened", pin ? "F9" : "20s", plan.Title));
            planUntil = pin ? DateTime.MaxValue : DateTime.Now.AddSeconds(20);
            planSave = plan.SavedAt;
            footer = pin ? "" : L.Get("plan.timeout");
            overlay.ShowPlan(plan, footer);
        }

        internal void UpdatePlan(Rectangle area, PlanView plan, bool canOpen)
        {
            if (DateTime.Now > planUntil) ClosePlan("20s");
            if (plan == null) return;
            // A manually opened panel can show text results before the icon cache is ready.
            if (!Art.Done && !overlay.PlanOpen) return;
            bool fresh = plan.Aspect != planned || plan.InRun && !wasRun;
            planned = plan.Aspect;
            wasRun = plan.InRun;
            if (fresh && canOpen)
            {
                overlay.Place(area);
                // A new weapon or run refreshes a panel opened with F9 without giving it the 20-second limit.
                OpenPlan(plan, Pinned);
            }
            else if (overlay.PlanOpen && plan.SavedAt != planSave)
            {
                planSave = plan.SavedAt;
                overlay.ShowPlan(plan, footer);
                overlay.Notice(L.Get("plan.updated"), "", 2);
            }
        }

        static string Keepsakes(PlanView v) =>
            string.Join("\n", v.Keepsakes.Select((k, i) => $"{i + 1}. {v.Name(k.id)}\n   {k.why}"));

        void ClearKeepsake()
        {
            if (kit == "") return;
            kit = "";
            overlay.ClearNotice();
        }

        internal void UpdateKeepsake(Rectangle area, PlanView plan, bool choosing)
        {
            if (choosing && plan != null)
            {
                doorSave = plan.SavedAt;
                HideSwap();
            }
            if (!choosing || plan == null || plan.Keepsakes.Count == 0 || Pinned)
            {
                ClearKeepsake();
                return;
            }
            ClosePlan("keepsake");
            var text = Keepsakes(plan) + (plan.Held == "" ? "" : L.Format("plan.held", plan.Name(plan.Held)));
            if (kit == text) return;
            kit = text;
            overlay.Place(area);
            overlay.Notice(L.Get(plan.InRun ? "plan.next" : "plan.start"), text, 3600);
        }

        static bool SwapsKeepsake(PlanView plan) => plan != null && plan.Swap && plan.Keepsakes.Count > 0;

        void HideSwap()
        {
            if (!swapShown) return;
            swapShown = false;
            overlay.ClearNotice();
        }

        internal void ShowExit(Rectangle area, PlanView plan)
        {
            // Keep the keepsake advice until the player closes the keepsake screen or leaves the room.
            // The game saves on entering the next room, not when the keepsake changes.
            if (SwapsKeepsake(plan))
            {
                if (plan.SavedAt == doorSave || overlay.PlanOpen) HideSwap();
                else if (!swapShown)
                {
                    swapShown = true;
                    overlay.Place(area);
                    overlay.Notice(L.Get("plan.next"), Keepsakes(plan), 3600);
                }
                return;
            }
            HideSwap();
            // An open panel only delays this notice. Show it once the panel closes.
            if (plan == null || plan.SavedAt == doorSave || !plan.DoorsOpen || overlay.PlanOpen) return;
            doorSave = plan.SavedAt;
            overlay.Place(area);
            overlay.Notice(L.Get("door.next"), string.Join("\n", plan.Doors.Select(t =>
                (t.Key == L.Get("plan.door") ? "" : t.Key + " ") + t.Value)), 10);
        }
    }
}
