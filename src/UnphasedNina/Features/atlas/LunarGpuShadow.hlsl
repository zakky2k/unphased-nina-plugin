// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

Texture2D<uint> elevation : register(t0);
Texture2D<uint> northCap : register(t1);
Texture2D<uint> southCap : register(t2);
Texture2D<uint> coarseMask : register(t3);
RWTexture2D<uint> result : register(u0);
cbuffer Scene : register(b0) {
    float4 observer, right, up, sun;
    float4 crop;      // left, top, dx, dy
    float4 camera;    // distance, tangent, step, highest km
    float4 shape;     // output width/height, DEM width/height
    float4 settings;  // radius datum, lunar radius, near reach, near field enabled
    float4 polar;     // cap size, pitch, twilight min incidence
};
static const float Pi = 3.14159265358979323846;
#ifdef PLANET_TERRAIN
// The standalone renderer composites the resulting occlusion with native
// slopes, regional transitions and night brightness. All distances are km.
#define Solar (observer.w)
#else
static const float Solar = .00465;
#endif

// HLSL's built-in inverse trig approximations can shift native DEM samples.
// Reduce the atan argument to [-tan(pi/8), tan(pi/8)] before evaluating.
float PreciseAtan2(float y, float x) {
    float ax = abs(x), ay = abs(y);
    float ratio = min(ax, ay) / max(max(ax, ay), 1e-30);
    bool shift = ratio > .41421356237;
    float t = shift ? (ratio - 1) / (ratio + 1) : ratio;
    float q = t * t;
    float p = 1 + q * (-1.0/3 + q * (1.0/5 + q * (-1.0/7 + q * (1.0/9
        + q * (-1.0/11 + q * (1.0/13 + q * (-1.0/15 + q / 17)))))));
    float angle = t * p + (shift ? Pi * .25 : 0);
    if (ay > ax) angle = Pi * .5 - angle;
    if (x < 0) angle = Pi - angle;
    return y < 0 ? -angle : angle;
}

float Node(int2 p) {
    int w = (int)shape.z;
    int x = (p.x + w) % w;
    int y = clamp(p.y, 0, (int)shape.w - 1);
#ifdef PLANET_TERRAIN
    if (up.w == 0) x = clamp(p.x, 0, w - 1);
    uint bits = right.w == 0 ? elevation.Load(int3(x, y, 0)) : northCap.Load(int3(x, y, 0));
    return asfloat(bits);
#elif defined(FLOAT_OVERVIEW)
    return asfloat(elevation.Load(int3(x, y, 0)));
#else
    uint pair = elevation.Load(int3(x / 2, y, 0));
    return ((pair >> ((x & 1) * 16)) & 65535) * .0005;
#endif
}

float CapNode(int2 p, bool north) {
    p = clamp(p, 0, (int)polar.x - 1);
    uint pair = north ? northCap.Load(int3(p.x / 2, p.y, 0)) : southCap.Load(int3(p.x / 2, p.y, 0));
    return ((pair >> ((p.x & 1) * 16)) & 65535) * .0005;
}

float CapHeight(float latitude, float longitude) {
    float rho = 2 * settings.y * tan((Pi * .5 - abs(latitude)) * .5);
    float s, c;
    sincos(longitude, s, c);
    bool north = latitude >= 0;
    float2 pos = (polar.x * .5 - .5) + rho / polar.y * float2(s, north ? c : -c);
    int2 cell = (int2)floor(pos);
    float2 f = frac(pos);
    return lerp(lerp(CapNode(cell, north), CapNode(cell + int2(1,0), north), f.x),
        lerp(CapNode(cell + int2(0,1), north), CapNode(cell + 1, north), f.x), f.y);
}

float CapWeight(float v) {
#ifdef FLOAT_OVERVIEW
    return 0;
#else
    return polar.x > 0 ? smoothstep(75, 79, abs((.5 - v) * 180)) : 0;
#endif
}

float HeightUv(float u, float v) {
    float2 pos = float2(u * shape.z - .5, clamp(v * shape.w - .5, 0.0, shape.w - 1));
    int2 cell = (int2)floor(pos);
    float2 f = frac(pos);
    float value = lerp(lerp(Node(cell), Node(cell + int2(1,0)), f.x),
        lerp(Node(cell + int2(0,1)), Node(cell + 1), f.x), f.y);
    float weight = CapWeight(v);
    return weight > 0 ? lerp(value, CapHeight((.5 - v) * Pi, (u - .5) * 2 * Pi), weight) : value;
}

float2 Coordinates(float3 n) {
    float z = clamp(n.z, -1.0, 1.0);
    return float2(.5 + PreciseAtan2(n.y, n.x) / (2 * Pi),
        .5 - PreciseAtan2(z, sqrt(max(0.0, 1 - z * z))) / Pi);
}

float Height(float3 n) {
    float2 uv = Coordinates(n);
#ifdef PLANET_TERRAIN
    // polar carries west/south/east/north bounds in degrees for geographic grids.
    float2 offset = float2(frac(uv.x - .5 - polar.x / 360) * 360, polar.w - (.5 - uv.y) * 180);
    float2 cell = offset / (polar.zw - polar.xy);
    if (any(cell < 0) || any(cell > 1)) return -1e6;
    float height = HeightUv(cell.x, cell.y);
    return (asuint(height) & 0x7f800000) == 0x7f800000 ? -1e6 : height;
#else
    return HeightUv(uv.x, uv.y);
#endif
}

float LocalIncidence(float3 n) {
    float2 uv = Coordinates(n);
    float latitude = (.5 - uv.y) * Pi, longitude = (uv.x - .5) * 2 * Pi;
    float cellKm = settings.y * (2 * Pi) / shape.z;
    float du = .5 / shape.z, dv = .5 / shape.w;
    float east = (HeightUv(uv.x + du, uv.y) - HeightUv(uv.x - du, uv.y)) / (cellKm * max(.05, cos(latitude)));
    float north = (HeightUv(uv.x, uv.y - dv) - HeightUv(uv.x, uv.y + dv)) / cellKm;
    float weight = CapWeight(uv.y);
    if (weight > 0) {
        float rho = 2 * settings.y * tan((Pi * .5 - abs(latitude)) * .5);
        float dLon = min(polar.y / max(1e-10, rho), 3 * Pi / 180);
        float dLat = polar.y / settings.y;
        float capEast = (CapHeight(latitude, longitude + dLon) - CapHeight(latitude, longitude - dLon))
            / (2 * max(polar.y, settings.y * cos(latitude) * dLon));
        float capNorth = (CapHeight(latitude + dLat, longitude) - CapHeight(latitude - dLat, longitude)) / (2 * polar.y);
        east = lerp(east, capEast, weight);
        north = lerp(north, capNorth, weight);
    }
    float3 eastAxis = float3(-sin(longitude), cos(longitude), 0);
    return dot(normalize(n - eastAxis * clamp(east, -.75, .75) - cross(n, eastAxis) * clamp(north, -.75, .75)), sun.xyz);
}

float Obstruction(float arc, float3 n, float3 toward, float localKm, float tanElevation) {
    float s, c;
    sincos(arc, s, c);
    float sampleKm = Height(n * c + toward * s);
#ifdef PLANET_TERRAIN
    if (sampleKm < -1e5) return -1;
#endif
    float radius = settings.x + sampleKm;
    float horizontal = radius * s;
    float sinHalf = sin(arc * .5);
    return (sampleKm - localKm - 2 * radius * sinHalf * sinHalf - horizontal * tanElevation) / (horizontal * Solar);
}

float Occlusion(float3 n, float incidence, float pixel, bool signedHorizon) {
    float localKm = Height(n), step = camera.z;
#ifdef PLANET_TERRAIN
    if (localKm < -1e5) return 0;
#endif
    float room = (camera.w - localKm) / settings.x;
    float cosine = sqrt(max(0.0, 1 - incidence * incidence));
    if (cosine < 1e-6) return 0;
    float tanElevation = incidence / cosine;
    float lower = tanElevation - Solar;
    if (room <= 0 && (!signedHorizon || lower >= 0)) return 0;
    float reach;
    if (signedHorizon && lower < 0)
        reach = min(.12 + max(0.0, -2 * tanElevation), sqrt(lower * lower + 2 * max(0.0, room)) - lower);
    else {
        lower = max(0.0, lower);
        reach = min(.12, 2 * room / (sqrt(lower * lower + 2 * room) + lower));
    }
    float3 toward = (sun.xyz - n * incidence) / cosine;
    float fine = step;
    if (settings.w > 0) {
        float longitude = PreciseAtan2(n.y, n.x);
        float3 east = float3(-sin(longitude), cos(longitude), 0);
        float3 north = cross(n, east);
        float cellKm = settings.y * (2 * Pi) / shape.z;
        float columns = cellKm * max(.001, sqrt(max(0.0, 1 - n.z * n.z))) / max(.001, abs(dot(toward, east)));
        float rows = cellKm / max(.001, abs(dot(toward, north)));
        float spacing = min(columns, rows);
        float weight = CapWeight(Coordinates(n).y);
        if (weight >= 1) spacing = polar.y;
        else if (weight > 0) spacing = min(spacing, polar.y);
        float floorKm = max(.03, pixel * .5 * settings.x);
        if (floorKm < step * settings.x)
            fine = clamp(spacing, floorKm, step * settings.x) / settings.x;
    }
    float deepest = -1, bestArc = 0;
    float near = settings.z / settings.x;
    [loop]
    for (float arc = fine; arc <= reach; arc += arc < near ? fine : step) {
        float candidate = Obstruction(arc, n, toward, localKm, tanElevation);
        if (candidate >= 1) return 1;
        if (candidate > deepest) { deepest = candidate; bestArc = arc; }
    }
    float stride = bestArc < near ? fine : step;
    if (settings.w > 0 && bestArc > stride) {
        deepest = max(deepest, Obstruction(bestArc - .5 * stride, n, toward, localKm, tanElevation));
        if (bestArc + .5 * stride <= reach)
            deepest = max(deepest, Obstruction(bestArc + .5 * stride, n, toward, localKm, tanElevation));
        if (deepest >= 1) return 1;
    }
    return deepest == -1 ? 0 : .5 + (asin(deepest) + deepest * sqrt(1 - deepest * deepest)) / Pi;
}

float3 SurfaceNormal(float2 p, float r2) {
    float s2 = r2 * camera.y * camera.y;
    float z = (camera.x * s2 + sqrt(1 - r2)) / (1 + s2);
    return observer.xyz * z + (right.xyz * p.x - up.xyz * p.y) * ((camera.x - z) * camera.y);
}

float IncidenceAt(float2 p, float fallback) {
    float r2 = dot(p, p);
    return r2 > 1 ? fallback : dot(SurfaceNormal(p, r2), sun.xyz);
}

float Coverage(float2 p, float footprint) {
    float r2 = dot(p, p);
    if (r2 > 1) return 0;
    float pixel = max(crop.z, crop.w);
    float3 n = SurfaceNormal(p, r2);
    float incidence = dot(n, sun.xyz);
#ifdef PLANET_TERRAIN
    // Return the shadow fraction only. The caller applies the grazing-light
    // blend once, after combining all terrain layers at this location.
    if (incidence <= sun.w || incidence >= .7) return 0;
    return Occlusion(n, incidence, pixel, true);
#else
    float coverage = 1;
    if (incidence > polar.z && incidence < 2 * Solar) {
        float tanSun = incidence / sqrt(1 - incidence * incidence);
        float upper = (tanSun + Solar) / (1 - tanSun * Solar);
        float localKm = Height(n);
        if (upper >= 0 || settings.x + localKm >= settings.x * sqrt(1 + upper * upper)) {
            float local = LocalIncidence(n);
            if (incidence > 0 || local > 0) {
                float occlusion = Occlusion(n, incidence, pixel, true);
                float shade = 1 - (1 - occlusion) * saturate(local * 5);
                coverage = incidence <= 0 ? shade : lerp(shade, occlusion, smoothstep(0, 2 * Solar, incidence));
            }
        }
    } else if (incidence > 0) {
        float emission = dot(n, observer.xyz) - 1 / camera.x;
        float daylight = 1;
        if (incidence * max(emission, sqrt(pixel)) <= 6 * (crop.z + crop.w)) {
            float2 x = float2(.5 * crop.z, 0), y = float2(0, .5 * crop.w);
            float edgeWidth = abs(IncidenceAt(p+x, incidence) - IncidenceAt(p-x, incidence))
                + abs(IncidenceAt(p+y, incidence) - IncidenceAt(p-y, incidence));
            if (edgeWidth > 1e-7) daylight = smoothstep(0, 3 * edgeWidth, incidence);
        }
        coverage = 1 - daylight * (1 - Occlusion(n, incidence, pixel, false));
    }
    return coverage * saturate((1 - sqrt(r2)) / (pixel * footprint) + .5);
#endif
}

[numthreads(8, 8, 1)]
void main(uint3 id : SV_DispatchThreadID) {
    if (id.x >= shape.x || id.y >= shape.y) return;
    float2 p = crop.xy + (float2(id.xy) + .5) * crop.zw;
    result[id.xy] = (uint)round(255 * Coverage(p, 1));
}

int ReadMask(int2 p) { return (int)coarseMask.Load(int3(p, 0)); }

[numthreads(8, 8, 1)]
void refine(uint3 id : SV_DispatchThreadID) {
    if (id.x >= shape.x || id.y >= shape.y) return;
    int2 cell = (int2)id.xy;
    int a = ReadMask(cell);
    if (cell.x <= 0 || cell.y <= 0 || cell.x >= shape.x - 1 || cell.y >= shape.y - 1
        || (abs(a - ReadMask(cell + int2(-1, 0))) < 48 && abs(a - ReadMask(cell + int2(1, 0))) < 48
        && abs(a - ReadMask(cell + int2(0, -1))) < 48 && abs(a - ReadMask(cell + int2(0, 1))) < 48)) {
        result[id.xy] = a << 24;
        return;
    }
    float2 p = crop.xy + (float2(id.xy) + .5) * crop.zw;
    float2 q = crop.zw * .25;
    float sum = Coverage(p - q, .5) + Coverage(p + q, .5)
        + Coverage(p + float2(-q.x, q.y), .5) + Coverage(p + float2(q.x, -q.y), .5);
    result[id.xy] = (uint)round(sum * (255 * .25)) << 24;
}

float Reflectance(float incidence, float emission) {
    float light = max(0.0, incidence);
    return 1.55 * light / (light + max(.025, emission)) + .225 * light;
}

[numthreads(8, 8, 1)]
void slopes(uint3 id : SV_DispatchThreadID) {
    if (id.x >= shape.x || id.y >= shape.y) return;
    float2 p = crop.xy + (float2(id.xy) + .5) * crop.zw;
    float r2 = dot(p, p);
    float gain = 1;
    if (r2 <= 1) {
        float3 n = SurfaceNormal(p, r2);
        float incidence = dot(n, sun.xyz);
        float emission = dot(n, observer.xyz) - 1 / camera.x;
        if (incidence > 0 && emission > .06) {
            float local = LocalIncidence(n);
            float raw = sqrt((.12 + Reflectance(local, emission)) / (.12 + Reflectance(incidence, emission)));
            gain = 1 + (clamp(raw, .45, 1.40) - 1) * saturate((emission - .06) * 5)
                * smoothstep(0, 2 * Solar, incidence);
        }
    }
    result[id.xy] = asuint(gain);
}
