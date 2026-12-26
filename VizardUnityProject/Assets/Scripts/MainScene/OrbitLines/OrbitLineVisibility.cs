// Copyright (c) 2026 Autonomous Vehicle Systems Lab, University of Colorado at Boulder
// SPDX-License-Identifier: ISC

using VizProtobufferMessage;

/// <summary>Keep the four View switches independent of spacecraft selections and reference frames.</summary>
internal sealed class OrbitLineVisibility
{
    internal enum Kind { Orbit, Trajectory, OrbitTrack, TrajectoryTrack }
    internal enum Rule { Script, Show, Hide, Fleet }

    internal sealed class Group
    {
        // An initially hidden group can be opened by View (the fleet), a script
        // (a lasting selection) or a right-click (a temporary selection).
        private enum Scope { Fleet, InitiallyOff, ScriptSelection }
        private Scope scope;
        private bool enabled;
        private int temporaryShows;

        internal bool Enabled
        {
            get => enabled;
            set
            {
                // View and broadcast switches preserve any existing selection.
                if (AwaitingFirstSelection) scope = Scope.Fleet;
                enabled = value;
            }
        }

        private bool AwaitingFirstSelection => scope == Scope.InitiallyOff && temporaryShows == 0;
        internal bool ShowInherited => enabled && scope == Scope.Fleet;
        internal bool ShowRequiresView => !enabled && !AwaitingFirstSelection;

        internal void Begin(bool allowSelection)
        {
            scope = allowSelection && !enabled ? Scope.InitiallyOff : Scope.Fleet;
            temporaryShows = 0;
        }

        internal void ChangeOverride(Rule previous, Rule next)
        {
            if (scope != Scope.InitiallyOff || previous == next) return;
            // Removing the last temporary Show restores the original off state.
            // View can then enable the whole fleet, including in older recordings.
            if (next == Rule.Show)
            {
                if (temporaryShows == 0) enabled = true;
                temporaryShows++;
            }
            else if (previous == Rule.Show)
            {
                temporaryShows--;
                if (temporaryShows != 0) return;
                if (!enabled) scope = Scope.Fleet; // Respect an explicit View off.
                enabled = false;
            }
        }

        internal void ObserveScript(int value)
        {
            if (scope != Scope.InitiallyOff || value != 1) return;
            if (AwaitingFirstSelection) enabled = true;
            scope = Scope.ScriptSelection;
        }

        internal bool Visible(int value, Rule rule)
        {
            if (!enabled) return false;
            return rule switch
            {
                Rule.Show => true,
                Rule.Hide => false,
                Rule.Fleet => ShowInherited,
                _ => value == 1 || (value == 0 && ShowInherited)
            };
        }
    }

    internal static readonly Group Orbit = new() { Enabled = true };
    internal static readonly Group Trajectory = new();
    internal static readonly Group OrbitTrack = new();
    internal static readonly Group TrajectoryTrack = new();
    private static readonly Group[] Groups = { Orbit, Trajectory, OrbitTrack, TrajectoryTrack };

    internal static void Reset()
    {
        foreach (var group in Groups) group.Begin(false);
    }

    internal static void BeginScenario(VizMessage frame)
    {
        foreach (var group in Groups) group.Begin(!DataManager.InNoDisplayMode);
        foreach (var craft in frame.Spacecraft)
        {
            if (craft.ParentSpacecraftName.Length != 0) continue;
            Orbit.ObserveScript(craft.ShowOsculatingOrbitLine);
            Trajectory.ObserveScript(craft.ShowTrueTrajectoryLine);
            OrbitTrack.ObserveScript(craft.ShowOsculatingGroundTrack);
            TrajectoryTrack.ObserveScript(craft.ShowTrueTrajectoryGroundTrack);
        }
    }

    // The overrides belong to the scene object and survive seeking without altering the recording.
    private Rule[] overrides;
    internal Rule this[Kind kind]
    {
        get => overrides?[(int)kind] ?? Rule.Script;
        set
        {
            Groups[(int)kind].ChangeOverride(this[kind], value);
            overrides ??= new Rule[Groups.Length];
            overrides[(int)kind] = value;
        }
    }

    internal static bool ShowRequiresView(Kind kind) => Groups[(int)kind].ShowRequiresView;

    internal bool Visible(Kind kind, VizMessage.Types.Spacecraft craft)
    {
        int value = kind switch
        {
            Kind.Orbit => craft.ShowOsculatingOrbitLine,
            Kind.Trajectory => craft.ShowTrueTrajectoryLine,
            Kind.OrbitTrack => craft.ShowOsculatingGroundTrack,
            _ => craft.ShowTrueTrajectoryGroundTrack
        };
        var group = Groups[(int)kind];
        group.ObserveScript(value);
        return group.Visible(value, this[kind]);
    }
}
