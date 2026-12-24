/*
 ISC License

 Copyright (c) 2026, Autonomous Vehicle Systems Lab, University of Colorado at Boulder

 Permission to use, copy, modify, and/or distribute this software for any
 purpose with or without fee is hereby granted, provided that the above
 copyright notice and this permission notice appear in all copies.

 THE SOFTWARE IS PROVIDED "AS IS" AND THE AUTHOR DISCLAIMS ALL WARRANTIES
 WITH REGARD TO THIS SOFTWARE INCLUDING ALL IMPLIED WARRANTIES OF
 MERCHANTABILITY AND FITNESS. IN NO EVENT SHALL THE AUTHOR BE LIABLE FOR
 ANY SPECIAL, DIRECT, INDIRECT, OR CONSEQUENTIAL DAMAGES OR ANY DAMAGES
 WHATSOEVER RESULTING FROM LOSS OF USE, DATA OR PROFITS, WHETHER IN AN
 ACTION OF CONTRACT, NEGLIGENCE OR OTHER TORTIOUS ACTION, ARISING OUT OF
 OR IN CONNECTION WITH THE USE OR PERFORMANCE OF THIS SOFTWARE.

 */

using UnityEngine;

/// <summary>Tracks the rendered geometry of a runtime GLB instance for planet reflections.</summary>
public sealed class GlbModel : MonoBehaviour
{
    private Renderer[] meshes;

    internal static bool TryGetAssemblyBounds(SpacecraftController vehicle, out Bounds bounds)
    {
        bounds = default;
        if (!vehicle) return false;

        bool found = false;
        IncludeModel(vehicle, ref bounds, ref found);
        var parts = SpacecraftStateUtilities.ParentAndEffectorDictionary;
        if (vehicle.spacecraftName != null && parts != null && parts.TryGetValue(vehicle.spacecraftName, out var indices))
        {
            foreach (int index in indices)
            {
                var part = SpacecraftStateUtilities.GetSpacecraftObject(index);
                if (part && part.TryGetComponent<SpacecraftController>(out var effector))
                    IncludeModel(effector, ref bounds, ref found);
            }
        }
        return found;
    }

    private static void IncludeModel(SpacecraftController body, ref Bounds bounds, ref bool found)
    {
        var model = body.spacecraftModel;
        if (!model || !model.activeInHierarchy || !model.TryGetComponent<GlbModel>(out var glb)) return;

        // Cache renderer references on the clone, but use current world bounds as the joints move.
        glb.meshes ??= model.GetComponentsInChildren<Renderer>(true);
        foreach (var mesh in glb.meshes)
        {
            if (!mesh || !mesh.enabled || !mesh.gameObject.activeInHierarchy) continue;
            if (found) bounds.Encapsulate(mesh.bounds);
            else bounds = mesh.bounds;
            found = true;
        }
    }
}
