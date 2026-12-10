using System.Collections.Generic;

namespace GameSystems.Cover
{
    /// <summary>
    /// Which data keys belong to an owner question in COVER_PLAN §14. All 14 were decided on 2026-12-11 (delegated owner
    /// decision): every recommended default was accepted, so the values in cover.data.json and cover-profiles.data.json are
    /// now the decided defaults, not placeholders. Changing an answer later is still a data-only change. Keys are dotted
    /// paths into cover.data.json ("cover.") or cover-profiles.data.json ("profiles."). A test checks that every key exists.
    /// Questions with no core key: Q1 (Cover on Q / gamepad B, in the Unity Input System asset, CV-U), Q12 (cover lands in
    /// Unity only; the web build is maintenance-only) and Q13 (the Unity port starts now; ALL IN on Unity).
    /// The list keeps its old name, Pending, so callers and the key test do not change.
    /// </summary>
    public static class CoverQuestions
    {
        public sealed class Entry
        {
            public readonly string Key;
            public readonly int[] Questions;
            public readonly string Note;
            public Entry(string key, int[] questions, string note) { Key = key; Questions = questions; Note = note; }
        }

        public static readonly IReadOnlyList<Entry> Pending = new[]
        {
            new Entry("cover.player.entryMode", new[] { 2 }, "tap to enter and leave (recommended) or hold to stay in cover"),
            new Entry("cover.player.exit.pull", new[] { 2 }, "pull-away exit strength; tap mode also leaves on a second press"),
            new Entry("cover.player.autoCrouch", new[] { 3 }, "auto-enter low cover in combat without a press (recommended false)"),
            new Entry("cover.player.autoCrouchRadius", new[] { 3 }, "reach of the auto-enter when it is on"),
            new Entry("cover.sources.vehicle.blocksBullets", new[] { 4 }, "cars stop police bullets on every tier (recommended true)"),
            new Entry("cover.sources.vehicle.glassStopsBullets", new[] { 4 }, "the cabin box stops bullets like today's trace (recommended true for v1)"),
            new Entry("cover.sources.props.barrier", new[] { 5 }, "new box prop: concrete barrier (recommended auto)"),
            new Entry("cover.sources.props.dumpster", new[] { 5 }, "new box prop: dumpster (recommended auto)"),
            new Entry("cover.sources.props.crate_stack", new[] { 5 }, "new box prop: crate stack (recommended auto)"),
            new Entry("cover.sources.props.planter_tall", new[] { 5 }, "new box prop: tall planter (recommended auto)"),
            new Entry("cover.sources.props.utility_box", new[] { 5 }, "new box prop: utility cabinet (recommended auto)"),
            new Entry("cover.player.exposeAfterFireS", new[] { 6 }, "firing reveals the player for 1.5 s; hiding helps lose wanted only through the existing timers"),
            new Entry("cover.npc.flushAfterS", new[] { 6 }, "a hidden player becomes a 'player in cover' belief after 6 s"),
            new Entry("cover.postures.blind.damageMul", new[] { 7 }, "blind fire: hands exposed at 0.15 damage, never invulnerable"),
            new Entry("cover.postures.blind.handsAboveLip", new[] { 7 }, "how far the hands rise above the lip in blind fire"),
            new Entry("cover.player.blind.handsExposed", new[] { 7 }, "false would make blind fire fully invulnerable (not recommended)"),
            new Entry("cover.player.abilities.dash", new[] { 8 }, "dash exists on every tier (recommended true)"),
            new Entry("cover.player.abilities.vault", new[] { 8 }, "vault exists on every tier (recommended true)"),
            new Entry("cover.player.abilities.wrap", new[] { 8 }, "wrap exists on every tier (recommended true)"),
            new Entry("cover.tiers.MINIMAL.dashScanHz", new[] { 8 }, "dash marker scan rate; only the cost changes per tier"),
            new Entry("profiles.profiles.police.arrestOnQuietS", new[] { 9 }, "contact officer approaches after 6 s of quiet (BUSTED flow)"),
            new Entry("profiles.profiles.police.contactCover", new[] { 9 }, "contact-and-cover pair on arrival"),
            new Entry("profiles.profiles.criminal", new[] { 10 }, "the whole armed-criminal profile (rates and gang clashes)"),
            new Entry("profiles.hostility", new[] { 6, 10 }, "who fights whom; police against gangs after the first ship"),
            new Entry("cover.sources.props.bin", new[] { 11 }, "bins are concealment only (recommended)"),
            new Entry("cover.sources.props.fence", new[] { 11 }, "fences are concealment only (recommended)"),
            new Entry("cover.sources.props.bench", new[] { 11 }, "benches are not cover (recommended)"),
            new Entry("cover.hud.promptPolicy", new[] { 14 }, "prompts only in combat (recommended), always, or never"),
            new Entry("cover.hud.promptRadius", new[] { 14 }, "prompt within 2 m of a valid rail"),
        };

        /// <summary>The keys that depend on <paramref name="question"/> (1..14).</summary>
        public static IEnumerable<string> KeysFor(int question)
        {
            foreach (var e in Pending)
                if (System.Array.IndexOf(e.Questions, question) >= 0) yield return e.Key;
        }
    }
}
