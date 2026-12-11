// GameSystems precipitation streaks for URP Shader Graph (SG_Precipitation): the port of extensions/weather/three-precip.js's
// rain, driven by GameSystems.Weather.Unity.PrecipitationLayer.
//
// Every drop is one quad of a static mesh with a static random seed; its place is computed here from a few globals, wrapped
// into a box that follows the camera, so a frame costs the CPU a handful of globals. A streak is stretched along the fall
// relative to the camera, never thinner than about 1.2 pixels (its alpha falls instead, no sub-pixel shimmer), fades in near
// the lens (nearer, a 3 cm streak reads as a thick bar) and out at the far side of the box. Quads past the drawn share
// collapse to a point.
//   Corner: x across (-0.5..0.5), y along (0 head .. 1 tail), z the drop's index / capacity, w unused
//   Seed:   four uniform randoms
// Globals (world frame, set by PrecipitationLayer once a frame):
//   _GS_Precip        x drawn share of the mesh's drops, y time (s), z alpha, w the metres one pixel spans at 1 m
//   _GS_PrecipCentre  xyz the box's centre
//   _GS_PrecipDir     xyz the streak direction (normalised), w the streak length (m)
//   _GS_PrecipVel     xyz the fall velocity (m/s), w the drop width (m)
//   _GS_PrecipColour  rgb the streak colour (linear, lit)
//   _GS_PrecipVolume  xyz the box (m), w the distance from the lens at which a streak is fully in (m; it starts at w / 3)
#ifndef GAMESYSTEMS_PRECIPITATION_INCLUDED
#define GAMESYSTEMS_PRECIPITATION_INCLUDED

float4 _GS_Precip;
float4 _GS_PrecipCentre;
float4 _GS_PrecipDir;
float4 _GS_PrecipVel;
float4 _GS_PrecipColour;
float4 _GS_PrecipVolume;

float3 GSPrecipVolume() { return max(_GS_PrecipVolume.xyz, 1.0); }

float3 GSPrecipDrop(float4 Seed)
{
    float3 volume = GSPrecipVolume();
    float speed = 0.85 + 0.3 * Seed.w;
    float3 p = Seed.xyz * volume + _GS_PrecipVel.xyz * (_GS_Precip.y * speed);
    float3 rel = p - _GS_PrecipCentre.xyz + 0.5 * volume;
    rel = rel - volume * floor(rel / volume) - 0.5 * volume;
    return _GS_PrecipCentre.xyz + rel;
}

void GSPrecipitationVertex_float(float4 Corner, float4 Seed, out float3 Position)
{
    float3 world = GSPrecipDrop(Seed);
    if (Corner.z >= _GS_Precip.x) { Position = TransformWorldToObject(world - float3(0.0, 1000.0, 0.0)); return; }
    float3 toCam = _WorldSpaceCameraPos - world;
    float dist = max(length(toCam), 1e-4);
    float3 dir = _GS_PrecipDir.xyz;
    float3 side = cross(dir, toCam / dist);
    float sl = length(side);
    side = sl > 1e-4 ? side / sl : float3(1.0, 0.0, 0.0);
    float width = _GS_PrecipVel.w * (0.7 + 0.6 * Seed.w);
    float wide = max(width, dist * _GS_Precip.w * 1.2);
    float len = _GS_PrecipDir.w * (0.75 + 0.5 * frac(Seed.w * 7.31));
    Position = TransformWorldToObject(world + side * (Corner.x * wide) - dir * (Corner.y * len));
}

void GSPrecipitation_float(float4 Corner, float4 Seed, float3 PosWS, out float3 BaseColor, out float Smoothness, out float3 Specular,
    out float Alpha, out float3 Emission)
{
    BaseColor = 0.0; Smoothness = 0.0; Specular = 0.0;
    float3 volume = GSPrecipVolume();
    float dist = length(PosWS - _WorldSpaceCameraPos);
    float width = _GS_PrecipVel.w * (0.7 + 0.6 * Seed.w);
    float wide = max(width, dist * _GS_Precip.w * 1.2);
    float nearIn = max(_GS_PrecipVolume.w, 0.03);
    float near = smoothstep(nearIn / 3.0, nearIn, dist);
    float far = 1.0 - smoothstep(volume.x * 0.5 * 0.55, volume.x * 0.5, dist);
    float across = 1.0 - abs(Corner.x * 2.0);
    float v = saturate(Corner.y);
    float streak = pow(saturate(across), 1.4) * lerp(1.0, 0.18, v) * smoothstep(0.0, 0.06, v);
    Alpha = _GS_Precip.z * near * far * (width / wide) * (0.6 + 0.4 * Seed.w) * streak;
    Emission = _GS_PrecipColour.rgb;
}

#endif
