// Copyright (c) 2026 Autonomous Vehicle Systems Lab, University of Colorado at Boulder
// SPDX-License-Identifier: ISC

// This is a viewing aid, independent of solar irradiance, exposure and planetshine.
// Keep the actual shadow edge. Only foreshortening fades smoothly, over the
// first ~20 degrees above the local horizon (sin(20 degrees) ~= 0.34).
half _ShadowBrightness;
half ShadowFill(half facing, half visibility)
{
    return _ShadowBrightness * (1 - saturate(visibility) * smoothstep(0, 0.34h, facing));
}
