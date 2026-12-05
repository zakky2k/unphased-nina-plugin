// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

Texture2DArray<uint> tiles : register(t0);
Texture2D<float4> maps : register(t1);
Texture2D<uint> slots : register(t2);
Texture2D<uint> lookup : register(t3);
RWTexture2D<uint> photo : register(u0);
RWTexture2D<uint> requests : register(u1);

cbuffer Scene : register(b0) {
    float4 observer, right, up, sun;
    float4 crop;       // left, top, dx, dy
    float4 camera;     // distance, tangent, day-side-only detail, night vision
    float4 shape;      // width, height, minimum incidence for full-size photo data, Kaguya coverage enabled
    float4 layers;     // NASA detail, regional photo, polar preview, lunar radius in km
    float4 passthrough; // blend enabled, colour, luminosity, filter radius in degrees
    float4 weights;    // WAC, Kaguya luminosity, early Kaguya detail, regional source is Kaguya
    float4 detailBand; // automatic Kaguya detail, broad NASA source, minimum NASA filter radius in u, 27k calibration enabled
};

static const float Pi = 3.14159265358979323846;
static const float Degrees = 180 / Pi;
static const float3 LightWeights = float3(.0722, .7152, .2126);

struct PhotoLayer {
    float4 rgba;      // BGR and coverage weight
    float lowLight;
};

// Use the same reduced-argument evaluation as the terrain compute shader.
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

float3 SurfaceNormal(float2 p, float r2) {
    float s2 = r2 * camera.y * camera.y;
    float z = (camera.x * s2 + sqrt(1 - r2)) / (1 + s2);
    return observer.xyz * z + (right.xyz * p.x - up.xyz * p.y) * ((camera.x - z) * camera.y);
}

uint PageId(int2 pixel, int4 grid) {
    int2 tile = pixel / grid.z;
    int columns = (grid.x + grid.z - 1) / grid.z;
    return (uint)(grid.w + tile.y * columns + tile.x);
}

uint Post(int2 pixel, int4 grid, bool discover) {
    uint page = PageId(pixel, grid);
    if (discover) {
        uint word = page >> 5;
        InterlockedOr(requests[uint2(word & 1023, word >> 10)], 1u << (page & 31));
        return 0;
    }
    uint slot = slots.Load(int3(page & 1023, page >> 10, 0));
    if (slot == 0) return 0;
    return tiles.Load(int4(pixel % grid.z, slot - 1, 0));
}

float3 Channels(uint sample) {
    return float3(sample & 255, (sample >> 8) & 255, (sample >> 16) & 255);
}

// An equirectangular base layer wraps in longitude and clamps its polar rows.
float3 Base(int source, float2 uv, bool discover) {
    int4 grid = (int4)maps.Load(int3(0, source, 0));
    float2 pos = uv * grid.xy - .5;
    pos.y = clamp(pos.y, 0, grid.y - 1);
    int2 p = (int2)floor(pos);
    float2 f = frac(pos);
    int x0 = (p.x + grid.x) % grid.x, x1 = (p.x + 1) % grid.x;
    int y1 = min(p.y + 1, grid.y - 1);
    float3 tl = Channels(Post(int2(x0, p.y), grid, discover));
    float3 tr = Channels(Post(int2(x1, p.y), grid, discover));
    float3 bl = Channels(Post(int2(x0, y1), grid, discover));
    float3 br = Channels(Post(int2(x1, y1), grid, discover));
    return (tl * (1 - f.x) + tr * f.x) * (1 - f.y)
        + (bl * (1 - f.x) + br * f.x) * f.y;
}

float4 ReadOverlay(int4 grid, float3 gains, float2 pos, bool discover) {
    pos -= .5;
    int2 p = (int2)floor(pos);
    float2 f = frac(pos);
    float4 blended = 0;
    [unroll] for (int j = 0; j < 2; j++) {
        [unroll] for (int i = 0; i < 2; i++) {
            int2 at = p + int2(i, j);
            if (any(at < 0) || any(at >= grid.xy)) continue;
            float tap = (i == 0 ? 1 - f.x : f.x) * (j == 0 ? 1 - f.y : f.y);
            if (tap <= 0) continue;
            uint value = Post(at, grid, discover);
            if (value >> 24 < 128) continue;
            blended += tap * float4(Channels(value), 1);
        }
    }
    if (blended.a <= 0) return 0;
    return float4(clamp(blended.rgb / blended.a * gains, 0, 255), saturate(blended.a));
}

float LightDelta(float4 tap, float centre) {
    return tap.a * (dot(tap.rgb, LightWeights) - centre);
}

PhotoLayer Overlay(int source, float2 lonlat, float filterDegrees, bool discover) {
    PhotoLayer result = (PhotoLayer)0;
    if (source == 0) return result;
    int4 grid = (int4)maps.Load(int3(0, source, 0));
    float4 geometry = maps.Load(int3(1, source, 0));
    float4 options = maps.Load(int3(2, source, 0));
    float4 gains = maps.Load(int3(3, source, 0));
    float2 pos;
    float spread;
    float weight = 1;
    if (options.x == 1) {
        float delta = lonlat.x - geometry.x;
        delta -= 360 * round(delta / 360);
        pos = float2(delta, geometry.y - lonlat.y) * geometry.z + .5;
        float2 nativeSize = grid.xy * geometry.w;
        if (any(pos < -.5) || any(pos > nativeSize + .5)) return result;
        if (options.y == 2) {
            float2 edge = min(pos, nativeSize - pos);
            weight = smoothstep(0, .02 * geometry.z, min(edge.x, edge.y));
        }
        pos /= geometry.w;
        if (options.y == 1) pos = clamp(pos, .5, grid.xy - .5);
        spread = filterDegrees * geometry.z / geometry.w;
    } else {
        float absolute = lonlat.y * geometry.w;
        if (absolute < max(options.z, gains.w)) return result;
        float rho = 2 * layers.w * tan((90 - absolute) * .5 / Degrees) / geometry.z;
        float s, c;
        sincos(lonlat.x / Degrees, s, c);
        float2 plane = rho * float2(s, c * geometry.w);
        float4 transform = maps.Load(int3(4, source, 0));
        pos = geometry.xy + float2(dot(transform.xy, plane), dot(transform.zw, plane));
        if (options.y != 1) weight = smoothstep(options.z, options.w, absolute);
        spread = filterDegrees * layers.w / (Degrees * geometry.z);
    }
    if (weight <= 0) return result;
    result.rgba = ReadOverlay(grid, gains.rgb, pos, discover);
    result.rgba.a *= weight;
    if (spread > 0 && (discover || result.rgba.a > 0)) {
        float2 step = float2(max(1.5, spread), 0);
        float light = dot(result.rgba.rgb, LightWeights);
        float delta = 0;
        [loop] for (int tap = 0; tap < 4; tap++) {
            float2 offset = tap < 2 ? step : step.yx;
            delta += LightDelta(ReadOverlay(grid, gains.rgb, pos + ((tap & 1) == 0 ? -offset : offset), discover), light);
        }
        result.lowLight = light + .125 * delta;
    }
    return result;
}

uint WacId(int sector, int level) { return lookup.Load(int3(sector * 2 + level, 1, 0)); }
bool HasWac(int sector) { return WacId(sector, 0) + WacId(sector, 1) != 0; }

PhotoLayer WacSector(int sector, float2 lonlat, float filterDegrees, bool discover) {
    PhotoLayer layer = Overlay(WacId(sector, 0), lonlat, filterDegrees, discover);
    if (layer.rgba.a > 0) return layer;
    return Overlay(WacId(sector, 1), lonlat, filterDegrees, discover);
}

PhotoLayer Wac(float2 lonlat, float filterDegrees, bool discover) {
    float east = lonlat.x < 0 ? lonlat.x + 360 : lonlat.x;
    float absolute = abs(lonlat.y);
    int quarter = min(3, (int)(east / 90));
    int hemisphere = lonlat.y >= 0 ? 0 : 5;
    bool polar = absolute >= 60;
    PhotoLayer layer = WacSector(hemisphere + (polar ? 4 : quarter), lonlat, filterDegrees, discover);
    if (!discover && layer.rgba.a <= 0) return layer;
    const float boundary = .08;
    float edge = boundary;
    if (polar) {
        if (!HasWac(hemisphere + quarter)) edge = min(edge, absolute - 60);
    } else {
        float sectorLongitude = east - quarter * 90;
        if (!HasWac(hemisphere + (quarter + 3) % 4)) edge = min(edge, sectorLongitude);
        if (!HasWac(hemisphere + (quarter + 1) % 4)) edge = min(edge, 90 - sectorLongitude);
        if (!HasWac(5 - hemisphere + quarter)) edge = min(edge, absolute);
        if (absolute > 60 - boundary) {
            float polarEdge = hemisphere == 0 ? 60.001 : -60.001;
            float cap = WacSector(hemisphere + 4, float2(lonlat.x, polarEdge), 0, discover).rgba.a;
            if (cap < 1) edge = min(edge, 60 - absolute + boundary * cap);
        }
    }
    layer.rgba.a *= smoothstep(0, boundary, edge);
    return layer;
}

uint KaguyaId(int2 cell) {
    if (cell.y < 0 || cell.y >= 60) return 0;
    cell.x = (cell.x + 120) % 120;
    // Copernicus tiles are contained in the already prepared regional package.
    if (layers.y != 0 && cell.x >= 51 && cell.x < 55 && cell.y >= 25 && cell.y < 29)
        return (uint)layers.y;
    return lookup.Load(int3(cell.x, cell.y + 2, 0));
}

PhotoLayer Regional(float2 lonlat, float filterDegrees, bool discover) {
    if (shape.w == 0) return Overlay((int)layers.y, lonlat, filterDegrees, discover);
    float longitude = lonlat.x >= 180 ? lonlat.x - 360 : lonlat.x;
    int2 cell = int2((int)floor((longitude + 180) / 3), (int)floor((90 - lonlat.y) / 3));
    PhotoLayer layer = Overlay(KaguyaId(cell), lonlat, filterDegrees, discover);
    if (!discover && layer.rgba.a <= 0) return layer;
    const float feather = .02;
    float2 fromEdge = float2(longitude + 180 - cell.x * 3, 90 - cell.y * 3 - lonlat.y);
    float edge = feather;
    if (fromEdge.x < feather && KaguyaId(cell + int2(-1, 0)) == 0) edge = min(edge, fromEdge.x);
    if (3 - fromEdge.x < feather && KaguyaId(cell + int2(1, 0)) == 0) edge = min(edge, 3 - fromEdge.x);
    if (fromEdge.y < feather && KaguyaId(cell + int2(0, -1)) == 0) edge = min(edge, fromEdge.y);
    if (3 - fromEdge.y < feather && KaguyaId(cell + int2(0, 1)) == 0) edge = min(edge, 3 - fromEdge.y);
    layer.rgba.a *= smoothstep(0, feather, edge);
    return layer;
}

float3 Linear(float3 x) {
    float3 s = x / 255;
    return lerp(pow((s + .055) / 1.055, 2.4), s / 12.92, step(s, .04045));
}

float3 Mix(float3 background, float4 over) {
    if (over.a <= 0) return background;
    if (over.a >= 1) return over.rgb;
    float3 light = lerp(Linear(background), Linear(over.rgb), over.a);
    float3 srgb = lerp(1.055 * pow(light, 1 / 2.4) - .055, 12.92 * light, step(light, .0031308));
    return clamp(srgb * 255, 0, 255);
}

uint3 DisplayChannels(float3 colours, float alpha) {
    int3 at = (int3)clamp(colours, 0, 255);
    float3 channels = float3(lookup.Load(int3(at.x, 0, 0)), lookup.Load(int3(at.y, 0, 0)), lookup.Load(int3(at.z, 0, 0)));
    return (uint3)(channels * alpha);
}

float3 NasaTone(float3 colours) {
    int3 at = (int3)clamp(colours, 0, 255);
    return float3(lookup.Load(int3(at.x, 62, 0)), lookup.Load(int3(at.y, 62, 0)), lookup.Load(int3(at.z, 62, 0)));
}

PhotoLayer Over(PhotoLayer foreground, PhotoLayer background) {
    float underneath = (1 - foreground.rgba.a) * background.rgba.a;
    if (underneath <= 0) return foreground;
    if (foreground.rgba.a <= 0) return background;
    float combined = foreground.rgba.a + underneath;
    float blend = underneath / combined;
    foreground.rgba = float4(lerp(foreground.rgba.rgb, background.rgba.rgb, blend), combined);
    foreground.lowLight = lerp(foreground.lowLight, background.lowLight, blend);
    return foreground;
}

float4 CalibrationTap(int2 at) {
    uint packed = lookup.Load(int3(at.x, 63 + at.y, 0));
    int2 offsets = int2((int)(packed << 16) >> 16, (int)packed >> 16);
    float2 valid = offsets != -32768;
    return float4(offsets * valid / 8, valid);
}

float4 Calibration(float2 uv) {
    if (detailBand.w == 0) return float4(0, 0, 1, 0);
    const int2 size = int2(120, 60);
    float2 pos = uv * size - .5;
    pos.y = clamp(pos.y, 0, size.y - 1);
    int2 p = (int2)floor(pos);
    float2 f = frac(pos);
    int x0 = (p.x + size.x) % size.x, x1 = (p.x + 1) % size.x;
    int y1 = min(p.y + 1, size.y - 1);
    float4 top = lerp(CalibrationTap(int2(x0, p.y)), CalibrationTap(int2(x1, p.y)), f.x);
    float4 bottom = lerp(CalibrationTap(int2(x0, y1)), CalibrationTap(int2(x1, y1)), f.x);
    float4 sum = lerp(top, bottom, f.y);
    return float4(sum.xy / max(sum.zw, 1e-6), sum.zw);
}

// Keep this in step with LunarPhotoBlend.Combine.
float3 BlendLayers(float3 nasa, float nasaLow, float3 broadNasa, PhotoLayer wac, PhotoLayer kaguya, float4 match) {
    float w = weights.x * wac.rgba.a, k = weights.y * kaguya.rgba.a;
    float detailWeight = (detailBand.x + weights.z) * kaguya.rgba.a;
    if (max(max(w, k), detailWeight) <= 0) return nasa;

    float nasaLight = dot(nasa, LightWeights), wacLight = dot(wac.rgba.rgb, LightWeights);
    float upperLow = nasaLow + w * match.z * (1 - passthrough.z) * (wac.lowLight + match.x - nasaLow);
    float upperDetail = lerp(nasaLight - nasaLow, wacLight - wac.lowLight, w);
    float residual = dot(kaguya.rgba.rgb, LightWeights) - kaguya.lowLight;
    float fine = lerp(clamp(residual, -19, 19), residual, detailBand.x);
    float detail = lerp(upperDetail, fine, detailWeight);

    float darkness = 1 - kaguya.lowLight / 255;
    float fallback = 70 * darkness * darkness;
    float incomingLow = kaguya.lowLight + lerp(fallback, match.y, match.w);
    float broadLight = dot(broadNasa, LightWeights);
    float brightness = clamp(lerp(upperLow, incomingLow, k) + detail, 0, 255);
    float3 nasaChroma = nasa - nasaLight;
    float3 wacChroma = wac.rgba.rgb - wacLight;
    float3 inheritedChroma = lerp(nasaChroma, broadNasa - broadLight, k);
    float3 chroma = lerp(lerp(nasaChroma, wacChroma, w) * (1 - k), inheritedChroma, passthrough.y);
    float brightest = max(1e-6, max(chroma.x, max(chroma.y, chroma.z)));
    float darkest = max(1e-6, -min(chroma.x, min(chroma.y, chroma.z)));
    float gamut = min(1, min((255 - brightness) / brightest, brightness / darkest));
    return brightness + gamut * chroma;
}

float NasaOverviewLight(float2 uv, bool discover) {
    return dot(NasaTone(Base(1, float2(frac(uv.x), uv.y), discover)), LightWeights);
}

float NasaLowLight(float2 uv, float3 nasa, bool discover) {
    float step = max(passthrough.w / 360, detailBand.z);
    float center = layers.x != 0 ? NasaOverviewLight(uv, discover) : dot(nasa, LightWeights);
    float sum = 0;
    [loop] for (int tap = 0; tap < 4; tap++) {
        float2 offset = tap < 2 ? float2(step, 0) : float2(0, 2 * step);
        sum += NasaOverviewLight(uv + ((tap & 1) == 0 ? -offset : offset), discover);
    }
    return .5 * center + .125 * sum;
}

float3 PhotoColour(float2 uv, float2 lonlat, bool discover) {
    bool blending = passthrough.x != 0;
    bool isKaguya = blending && weights.w != 0;
    bool usesKaguya = isKaguya && (detailBand.x > 0 || weights.z > 0);
    bool needsLowLight = blending && (weights.x > 0 || usesKaguya);
    float wacFilter = needsLowLight ? passthrough.w : 0;
    PhotoLayer regional = (PhotoLayer)0, wac = (PhotoLayer)0, kaguya = (PhotoLayer)0;
    if (!blending || (isKaguya ? usesKaguya : weights.x > 0))
        regional = Regional(lonlat, isKaguya ? passthrough.w : wacFilter, discover);
    if (isKaguya) kaguya = regional;
    else wac = regional;
    float3 broad = 0;
    if (detailBand.y != 0 && (discover || kaguya.rgba.a > 0))
        broad = NasaTone(Base((int)detailBand.y, uv, discover));
    if (blending && weights.y >= 1 && kaguya.rgba.a >= 1)
        return BlendLayers(0, 0, broad, wac, kaguya, Calibration(uv));
    if (blending ? weights.x > 0 && wac.rgba.a < 1 : wac.rgba.a <= 0)
        wac = Over(wac, Wac(lonlat, wacFilter, discover));
    if (blending ? weights.x > 0 && wac.rgba.a < 1 : wac.rgba.a <= 0)
        wac = Over(wac, Overlay((int)layers.z, lonlat, wacFilter, discover));
    int nasaId = layers.x == 0 ? 1 : (int)layers.x;
    if (!blending && wac.rgba.a >= 1) return wac.rgba.rgb;
    float3 nasa = Base(nasaId, uv, discover);
    if (blending) {
        nasa = NasaTone(nasa);
        float nasaLow = needsLowLight && (discover || max(wac.rgba.a, kaguya.rgba.a) > 0)
            ? NasaLowLight(uv, nasa, discover) : dot(nasa, LightWeights);
        return BlendLayers(nasa, nasaLow, broad, wac, kaguya, Calibration(uv));
    }
    return Mix(nasa, wac.rgba);
}

uint Pixel(uint2 id, bool discover) {
    float2 p = crop.xy + (float2(id) + .5) * crop.zw;
    float r2 = p.x * p.x + p.y * p.y;
    if (r2 > 1 || abs(p.y) >= 1) return 0;
    float3 normal = SurfaceNormal(p, r2);
    float longitude = PreciseAtan2(normal.y, normal.x);
    float z = clamp(normal.z, -1, 1);
    float latitude = PreciseAtan2(z, sqrt(max(0, 1 - z * z)));
    float2 uv = float2(.5 + longitude / (2 * Pi), .5 - latitude / Pi);
    float2 lonlat = float2(longitude, latitude) * Degrees;
    const float feather = .0093; // The same solar-disc feather as LunarShadowRelief.TerminatorBlendLimit.
    float fullDetail = shape.z < 0 ? min(0, shape.z + feather) : feather;
    float day = camera.z == 0 ? 1 : smoothstep(shape.z, fullDetail, dot(normal, sun.xyz));
    uint alpha = (uint)clamp((1 - sqrt(r2)) / max(crop.z, crop.w) * 255 + 128, 0, 255);
    float opacity = (float)alpha / 255;
    uint3 colour = 0;
    if (day > 0) colour = DisplayChannels(PhotoColour(uv, lonlat, discover), opacity);
    if (day < 1) {
        float3 baseColour = Base(1, uv, discover);
        uint3 overview = DisplayChannels(passthrough.x != 0 ? NasaTone(baseColour) : baseColour, opacity);
        colour = (uint3)round(lerp((float3)overview, (float3)colour, day));
    }
    if (camera.w != 0) colour = uint3(0, 0, (uint)(.7 * dot((float3)colour, float3(.0722, .7152, .2126))));
    return (alpha << 24) | (colour.z << 16) | (colour.y << 8) | colour.x;
}

[numthreads(8, 8, 1)]
void discover(uint3 id : SV_DispatchThreadID) {
    if (id.x < shape.x && id.y < shape.y) Pixel(id.xy, true);
}

[numthreads(8, 8, 1)]
void render(uint3 id : SV_DispatchThreadID) {
    if (id.x < shape.x && id.y < shape.y) photo[id.xy] = Pixel(id.xy, false);
}
