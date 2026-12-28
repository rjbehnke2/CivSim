// One collectible card, drawn whole into a texture (CardView.cs): a flat card turned in space by casting a ray through each
// pixel, its art, the effect of its kind, a rounded edge and a soft shadow. The effects were designed in docs/mockups/cards.html,
// where colours are mixed as screens store them, so the mixing here is done in gamma space too.
Shader "Kleio/Card"
{
    Properties
    {
        _Front ("Front", 2D) = "black" {} _Back ("Back", 2D) = "black" {} _Over ("Second picture", 2D) = "black" {}
        _L1 ("Layer 1", 2D) = "black" {} _L2 ("Layer 2", 2D) = "black" {} _L3 ("Layer 3", 2D) = "black" {}
        _L4 ("Layer 4", 2D) = "black" {} _L5 ("Layer 5", 2D) = "black" {} _L6 ("Layer 6", 2D) = "black" {}
    }
    SubShader
    {
        Cull Off ZWrite Off ZTest Always
        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5
            #include "UnityCG.cginc"

            sampler2D _Front, _Back, _Over, _L1, _L2, _L3, _L4, _L5, _L6;
            float4 _Light;  // where the light is over the card, 0 to 1 from its top left
            float4 _Turn;   // tilt about x, tilt about y, turned over (radians)
            float4 _Canvas; // the texture's width and height in card widths
            int _Effect;    // CardView.Effect

            static const float2 Half = float2(0.5, 0.7);

            struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };
            v2f vert(appdata_img v) { v2f o; o.pos = UnityObjectToClipPos(v.vertex); o.uv = v.texcoord; return o; }

            float4 Tex(sampler2D t, float2 uv, float2 dx, float2 dy)
            {
                float4 c = tex2Dgrad(t, uv, dx, dy);
                #ifndef UNITY_COLORSPACE_GAMMA
                c.rgb = LinearToGammaSpace(c.rgb);
                #endif
                return c;
            }
            float3 Over(float3 under, float4 c) { return lerp(under, c.rgb, c.a); }
            float3 SoftLight(float3 b, float3 s) { return s <= 0.5 ? b - (1 - 2 * s) * b * (1 - b) : b + (2 * s - 1) * (sqrt(b) - b); }
            float3 Rainbow(float h) { return saturate(0.62 + 0.5 * cos(6.2831853 * (h + float3(0, 0.67, 0.33)))); }
            float3 Hue(float h) { return 0.62 + 0.36 * (saturate(abs(frac(h + float3(0, 0.6666667, 0.3333333)) * 6 - 3) - 1) * 2 - 1); } // hsl(h, 95%, 62%)
            float3 Overlay(float3 b, float3 s) { return b <= 0.5 ? 2 * b * s : 1 - 2 * (1 - b) * (1 - s); }
            float Rounded(float2 p, float2 h, float r) { float2 d = abs(p) - h + r; return length(max(d, 0)) + min(max(d.x, d.y), 0) - r; }

            float4 frag(v2f i) : SV_Target
            {
                float2 q = (i.uv - 0.5) * _Canvas.xy;
                // The card's own axes in space: turned over about y, then tilted.
                float sx, cx, sy, cy; sincos(_Turn.x, sx, cx); sincos(_Turn.y + _Turn.z, sy, cy);
                float3 right = float3(cy, sx * sy, cx * sy), up = float3(0, cx, -sx), n = cross(right, up);
                const float eye = 3.4;
                float3 o = float3(0, 0, -eye), d = float3(q, eye);
                float facing = dot(d, n);
                float t = -dot(o, n) / (abs(facing) < 1e-4 ? 1e-4 : facing);
                float3 hit = o + d * t;
                float2 p = float2(dot(hit, right), dot(hit, up));
                bool back = facing < 0;
                if (back) p.x = -p.x;
                float edge = Rounded(p, Half, 0.046);
                float cover = saturate(0.5 - edge / max(fwidth(edge), 1e-5)) * step(1e-3, abs(facing));

                float2 uv = p / (2 * Half) + 0.5;           // from the bottom left, as textures are
                float2 dx = ddx(uv), dy = ddy(uv);
                float2 at = float2(uv.x, 1 - uv.y);         // from the top left, as the light is
                float2 light = _Light.xy;
                float3 c;
                if (back) c = Tex(_Back, uv, dx, dy).rgb;
                else
                {
                    c = Tex(_Front, uv, dx, dy).rgb;
                    if (_Effect == 0) // foil in the drawn lines alone: black times any colour is black
                    {
                        float2 v = (at - (0.3 + light * 0.4)) * 2 * Half;
                        float h = atan2(v.y, v.x) / 6.2831853;
                        float3 foil = Rainbow(h * 2 + light.x * 1.6 + 0.12 * sin(length(v) * 14 - light.y * 6));
                        float flash = pow(saturate(1 - abs(dot(at - light, normalize(float2(1, 0.45)))) * 2.6), 3);
                        c *= lerp(foil, 1, flash * 0.75);
                    }
                    else if (_Effect == 1) // ink that shines once the light has gone to the other side
                    {
                        float dark = saturate(1.15 - light.x * 1.1);
                        c *= 1 - 0.72 * dark * (1 - smoothstep(0.76, 0.84, at.y));
                        float4 g = Tex(_Over, uv, dx, dy); g.a *= dark;
                        c = Over(c, g);
                    }
                    else if (_Effect == 3) // cracked ice: each shard has its own colour (red), strength (green) and way round (blue)
                    {
                        float4 s = Tex(_Over, uv, dx, dy);
                        float3 foil = Hue(s.r + light.y * 0.55 + light.x * (s.b > 0.5 ? 1.39 : -1.17));
                        c = lerp(c, saturate(c / max(1 - foil, 0.02)), s.g * 0.85 * s.a);
                    }
                    else if (_Effect == 4) // fire in the cracks, hottest under the light
                    {
                        float near = length((at - light) * 2 * Half);
                        float heat = near < 0.5 ? lerp(1, 0.6, saturate((near - 0.14) / 0.36)) : lerp(0.6, 0.16, saturate((near - 0.5) / 0.46));
                        float4 g = Tex(_Over, uv, dx, dy);
                        g.rgb = lerp(g.rgb, float3(1, 0.95, 0.75), saturate(1 - near / 0.3) * 0.55 * g.a);
                        c += float3(0.3, 0.08, 0) * pow(saturate(1 - near / 0.55), 2);
                        c = Over(c, float4(g.rgb, g.a * heat));
                    }
                    else if (_Effect == 5) // a lamp's beam, behind the tower and turning with the light
                    {
                        float2 v = at * float2(300, 420) - float2(150, 112);
                        float turn = radians((light.x - 0.5) * 64 + (light.y - 0.3) * 20);
                        float2 w = float2(dot(v, float2(cos(turn), sin(turn))), dot(v, float2(-sin(turn), cos(turn))));
                        float along = abs(w.x), across = abs(w.y) / max(along * 0.194, 0.01);
                        float beam = (1 - smoothstep(0.82, 1.04, across)) * saturate(1 - along / 300) * 0.95;
                        float2 inside = step(float2(-130, -92), v) * step(v, float2(130, 220));
                        c = Over(c, float4(1, 0.96, 0.74, beam * inside.x * inside.y));
                        c = Over(c, Tex(_Over, uv, dx, dy));
                        float2 dir = normalize(float2(1, 0.12 + light.y * 0.5));
                        float band = saturate(1 - abs(dot((at - float2(light.x, 0.5)) * 2 * Half, dir)) / 0.4);
                        c = lerp(c, Overlay(c, float3(1, 0.91, 0.66)), band * 0.75);
                    }
                    else // cut paper: each sheet slides by its own depth; the last is the frame
                    {
                        float2 s = float2(-(light.x - 0.5) / 300, (light.y - 0.5) * 0.5 / 420);
                        c = Over(c, Tex(_L1, uv + s * -16, dx, dy));
                        c = Over(c, Tex(_L2, uv + s * -9, dx, dy));
                        c = Over(c, Tex(_L3, uv + s * -3, dx, dy));
                        c = Over(c, Tex(_L4, uv + s * 5, dx, dy));
                        c = Over(c, Tex(_L5, uv + s * 13, dx, dy));
                        c = Over(c, Tex(_L6, uv, dx, dy));
                    }
                }
                float2 g = (at - light) * 2 * Half;
                float shine = saturate(1 - length(g) / 0.75);
                c = SoftLight(saturate(c), 0.5 + (back ? 0.12 : 0.24) * shine - 0.1 * smoothstep(0.7, 1.4, length(g)));

                float shadow = 0.5 * (1 - smoothstep(-0.05, 0.075, Rounded(q + float2(0, 0.045), Half * float2(max(abs(cy), 0.04), cx) - 0.03, 0.05)));
                float a = cover + shadow * (1 - cover);
                c *= a > 0 ? cover / a : 0;
                #ifndef UNITY_COLORSPACE_GAMMA
                c = GammaToLinearSpace(c);
                #endif
                return float4(c, a);
            }
            ENDHLSL
        }
    }
}
