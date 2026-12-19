using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace AeroFlight;

internal sealed partial class FlightPanel
{
    internal static void Indicator(ImDrawListPtr d, Vector2 center, float radius,
        Vector2 offset, FlightSettings cfg, float scale, float clock)
    {
        float length = Math.Min(1, offset.Length());
        float reach = length * radius;
        float opacity = cfg.Opacity * .01f;
        float strength = Math.Clamp((length - cfg.Tuning.DeadZone) / (1 - cfg.Tuning.DeadZone), 0, 1);
        if (cfg.ShowCenter)
        {
            d.AddCircleFilled(center, 2.85f * scale, Opacity(0xff110a04, .55f * opacity), 14);
            d.AddCircleFilled(center, 1.45f * scale, Opacity(White, .8f * opacity), 14);
        }
        if (reach <= 4 * scale) return;

        var forward = Vector2.Normalize(offset);
        var lateral = new Vector2(-forward.Y, forward.X);
        float spacing = scale * 7.4f;
        float fadeIn = Math.Clamp((reach - 4 * scale) / (12 * scale), 0, 1);
        // Anchor the leading feather to the live input. Only the luminosity
        // moves while the stick is held, so the indicated direction stays exact.
        for (int i = (int)(reach / spacing); i >= 0; i--)
        {
            float distance = reach - i * spacing;
            float u = distance / reach;
            if (distance < 4 * scale) continue;
            float wave = .5f + .5f * MathF.Cos(distance / (60 * scale) * MathF.Tau - clock * 4.4f);
            float w = scale * (.75f + .25f * strength) * (.62f + .38f * u) * (i == 0 ? 1.30f : 1);
            var tip = center + forward * distance;
            float alpha = opacity * fadeIn * (.42f + .58f * strength) * Math.Clamp((distance - 4 * scale) / (9 * scale), 0, 1);
            alpha *= i == 0 ? .75f : (.14f + .32f * u) * (.65f + .35f * wave);
            uint color = Opacity(0xfffffaeb, alpha);
            var tail = tip - forward * 11.5f * w;
            var inset = tip - forward * 6 * w;
            d.AddTriangleFilled(tip, tail + lateral * 5.5f * w, inset, color);
            d.AddTriangleFilled(tip, inset, tail - lateral * 5.5f * w, color);
        }
    }
}
