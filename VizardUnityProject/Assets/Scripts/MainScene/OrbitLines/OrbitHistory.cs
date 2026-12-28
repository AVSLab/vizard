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
using System;
using Unity.Mathematics;

/// <summary>Storage shared by actual orbit lines and their reference frames.</summary>
internal static class OrbitHistory
{
    // Start with the requested size. On live appends, reserve 50% more room to
    // bound the copying cost without doubling memory across the entire formation.
    internal static int Capacity(int current, int required)
    {
        if (required <= current) return current;
        return Math.Max(required, Math.Max(8, current + current / 2));
    }

    internal static double[,] Resize(double[,] previous, int count, int columns, int firstRow)
    {
        // A rebuild (including compression) drops the old storage and any unused rows.
        if (firstRow == 0) return new double[count, columns];
        int capacity = previous.GetLength(0);
        if (count <= capacity) return previous;

        var history = new double[Capacity(capacity, count), columns];
        Array.Copy(previous, history, firstRow * columns);
        return history;
    }

    internal static void StoreFrame(double[,] rotations, int row, double3 position, double3 velocity, bool hill)
    {
        var frame = OrbitVectorMath.RelativeFrame(position, velocity, hill);
        for (int i = 0; i < 3; i++)
        {
            rotations[row, 3 * i] = frame.c0[i];
            rotations[row, 3 * i + 1] = frame.c1[i];
            rotations[row, 3 * i + 2] = frame.c2[i];
        }
    }
}
