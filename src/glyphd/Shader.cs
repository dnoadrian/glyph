namespace Glyph.Daemon;

static class Shader
{
    public const string Vertex = """
        #version 330 core
        void main() {
            // one triangle that covers the whole screen
            vec2 p = vec2((gl_VertexID << 1) & 2, gl_VertexID & 2);
            gl_Position = vec4(p * 2.0 - 1.0, 0.0, 1.0);
        }
        """;

    // Draws the character grid on the GPU:
    //  - keyframe A/B blended per pixel (colour), glyphs flip at a per-cell random moment
    //  - soft underlay + two glow layers from mip levels of the colour grid, slowly breathing
    //  - rare "twinkle": a character briefly swaps for another of the same brightness
    //  - CRT scanlines
    //  - for still pictures (uStill = 1) the app's own gentle animation: a soft band of light drifting
    //    across the picture and characters that shimmer into others of the same brightness
    public const string Fragment = """
        #version 330 core
        out vec4 o;
        uniform sampler2D uAtlas;
        uniform sampler2D uCellA, uCellB;     // texelFetch: rgb + glyph code
        uniform sampler2D uColA, uColB;       // linear + mipmaps: underlay / glow
        uniform vec2 uScreen, uOrigin, uCell, uGrid;
        uniform float uMix, uTime, uGlow, uTintOn, uStill;
        uniform vec3 uTint;
        uniform int uNG;
        uniform int uBinOf[48];
        uniform int uBinStart[8];
        uniform int uBinCount[8];
        uniform int uBinList[48];

        // optional colour: keep the brightness, take the hue from the chosen colour
        vec3 tint(vec3 c) {
            if (uTintOn < 0.5) return c;
            float l = clamp(dot(c, vec3(0.2126, 0.7152, 0.0722)) * 1.25, 0.0, 1.2);
            return l < 0.55 ? uTint * (l / 0.55) : mix(uTint, vec3(1.0), min(1.0, (l - 0.55) / 0.6));
        }

        float h21(vec2 p) { p = fract(p * vec2(123.34, 456.21)); p += dot(p, p + 45.32); return fract(p.x * p.y); }

        float glyph(int gi, bool bold, ivec2 lp) {
            int x = (gi + (bold ? uNG : 0)) * int(uCell.x) + lp.x;
            return texelFetch(uAtlas, ivec2(x, lp.y), 0).r;
        }

        void main() {
            vec2 px = vec2(gl_FragCoord.x, uScreen.y - gl_FragCoord.y);
            vec2 g = (px - uOrigin) / uCell;
            vec2 uv = g / uGrid;
            vec3 col = vec3(0.0);

            float breathe = 1.0 + 0.06 * sin(uTime * 0.52) + 0.03 * sin(uTime * 1.31 + 1.0);
            vec3 under = tint(mix(texture(uColA, uv).rgb, texture(uColB, uv).rgb, uMix));
            vec3 g1 = tint(mix(textureLod(uColA, uv, 1.6).rgb, textureLod(uColB, uv, 1.6).rgb, uMix));
            vec3 g2 = tint(mix(textureLod(uColA, uv, 3.3).rgb, textureLod(uColB, uv, 3.3).rgb, uMix));
            col += under * 0.40 + (g1 * 0.30 + g2 * 0.17) * breathe * uGlow;

            ivec2 cell = ivec2(floor(g));
            ivec2 lp = ivec2(px - (uOrigin + vec2(cell) * uCell));
            if (cell.x >= 0 && cell.y >= 0 && cell.x < int(uGrid.x) && cell.y < int(uGrid.y)) {
                vec4 A = texelFetch(uCellA, cell, 0);
                vec4 B = texelFetch(uCellB, cell, 0);
                float hs = h21(vec2(cell) + 0.5);
                int code = int(((hs < uMix) ? B.a : A.a) * 255.0 + 0.5);
                if (code != 255) {
                    int gi = code & 127;
                    bool bold = (code & 128) != 0;
                    float tick = floor(uTime * 2.5);
                    float swapRate = uStill > 0.5 ? 0.025 : 0.0035;
                    if (h21(vec2(cell) * 0.73 + tick * vec2(0.37, 0.91)) < swapRate) {
                        int b = uBinOf[gi];
                        if (b >= 0) gi = uBinList[uBinStart[b] + int(h21(vec2(cell) * 1.7 + tick) * float(uBinCount[b]) * 0.999)];
                    }
                    vec3 rgb = tint(mix(A.rgb, B.rgb, uMix));
                    float jit = 0.94 + 0.12 * h21(vec2(cell.x, cell.y * 31 + 7));
                    col += rgb * jit * glyph(gi, bold, lp);
                }
            }

            if (uStill > 0.5) {
                float w = 0.5 + 0.5 * sin((uv.x * 1.6 + uv.y * 0.9) * 6.2832 - uTime * 0.45);
                col *= 0.90 + 0.20 * w * w * w;
            }
            if (int(px.y) % 3 == 2) col *= 0.82;
            o = vec4(col, 1.0);
        }
        """;
}
