// Copyright (c) 2026 Autonomous Vehicle Systems Lab, University of Colorado at Boulder
// SPDX-License-Identifier: ISC

using System.Collections.Generic;
using Google.Protobuf;
using UnityEngine;

// One lightweight binding per object. Only visible bindings need a TextMeshPro instance.
// Group controls and the context menu change policies, never individual pooled GameObjects.
internal sealed class DynamicLabel
{
    internal enum Rule { Script, Show, Hide, Group }
    internal Rule ViewerRule { get; set; }
    internal bool Hovered { get; set; }
    private Vector2 offset;
    internal Vector2 Offset
    {
        set
        {
            if (offset.Equals(value)) return;
            offset = value;
            if (view) view.screenOffset = value;
        }
    }
    internal readonly GameObject Target;
    internal readonly string Name;
    private readonly string group;
    private readonly SpacecraftController craft;
    private readonly Stack<ObjectLabel> available;
    private ObjectLabel view;
    private string lastTitle, lastStatus;
    private ByteString lastColor;

    private static readonly Dictionary<string, Stack<ObjectLabel>> Pools = new();
    internal static bool SensorGroupChanged { get; set; }

    internal static void Reset()
    {
        Pools.Clear();
        SensorGroupChanged = false;
    }

    internal DynamicLabel(string name, GameObject target, string group, Vector2 offset,
        SpacecraftController craft = null)
    {
        Name = name;
        Target = target;
        this.group = group;
        this.craft = craft;
        Offset = offset;
        if (!Pools.TryGetValue(group, out available))
        {
            // Keep the group selectable in the Labels panel even when every label is off.
            LabelMaker.EnsureGroup(group);
            available = Pools[group] = new Stack<ObjectLabel>();
        }
    }

    internal static bool Visible(Rule viewer, int script, bool groupOn, bool hovered) => viewer switch
    {
        Rule.Show => true,
        Rule.Hide => false,
        Rule.Script when script == 1 => true,
        Rule.Script when script == -1 => false,
        _ => groupOn || hovered
    };

    internal bool Requested(int script, bool groupOn) => Visible(ViewerRule, script, groupOn, Hovered);

    internal void Display(string title, string status = "", ByteString color = null)
    {
        if (!view)
        {
            while (available.Count > 0 && !view) view = available.Pop();
            if (!view)
                view = LabelMaker.CreateLabel("", Name, Target, offset, group, group == "Locations" ? 0 : 1)
                    .GetComponent<ObjectLabel>();
            view.BindDynamic(Target.transform, craft, offset);
            view.gameObject.SetActive(true);
            lastTitle = null;
        }

        if (lastTitle == title && lastStatus == status && Equals(lastColor, color)) return;
        lastTitle = title;
        lastStatus = status;
        lastColor = color;
        view.SetDynamicText(title, status, color?.Length == 4
            ? new Color32(color[0], color[1], color[2], color[3])
            : new Color32(255, 255, 255, 255));
    }

    internal void Release()
    {
        if (!view) return;
        view.gameObject.SetActive(false);
        view.targetTransform = null;
        view.spacecraft = null;
        // Bound retained text meshes after a temporary "show all" on a dense scene.
        if (available.Count < 64) available.Push(view);
        else Object.Destroy(view.gameObject);
        view = null;
    }
}
