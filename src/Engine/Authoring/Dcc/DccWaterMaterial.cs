namespace AIGameEngine.Authoring.Dcc;

/// <summary>地形の水面に使う、底が透ける水の材質。ゲームに 1 つだけ置き、あれば上書きしない。</summary>
internal static class DccWaterMaterial{
    internal const string RelativePath="Assets/Materials/DccWater.cgesurface";
    internal const string Code="""
        //@blend Premultiplied
        //@normal
        //@readsscene
        //@value Shallow "浅い色" = 0.05,0.28,0.32
        //@value Deep "深い色" = 0.01,0.07,0.11
        //@value Clear "透き通る深さ" = 1.2
        //@value Ripple "さざ波" = 1
        // 地形の道具が書き出した静かな水。色と波は、上の値で変えられる。
        float2 WaterSlope(float2 place, float2 along, float wave, float speed, float time)
        {
            return along * cos(dot(place, along) * wave + time * speed);
        }
        float3 MaterialNormal(MaterialInputs m)
        {
            float2 place = m.WorldPosition.xz;
            float2 slope = WaterSlope(place, float2(0.80, 0.60), 2.1, 1.1, m.Time) * 0.018;
            slope += WaterSlope(place, float2(-0.45, 0.89), 3.7, 1.7, m.Time) * 0.013;
            slope += WaterSlope(place, float2(0.97, -0.24), 6.3, 2.3, m.Time) * 0.008;
            slope += WaterSlope(place, float2(-0.71, -0.70), 11.0, 3.1, m.Time) * 0.005;
            return m.VertexNormal + float3(slope.x, 0.0, slope.y) * Ripple.x;
        }
        void MaterialSurface(MaterialInputs m, inout MaterialOutputs o)
        {
            float along = max(dot(-m.View, m.CameraForward), 0.05);
            float thickness = max(m.SceneDepth - m.Depth, 0.0) / along;
            float hidden = 1.0 - exp(-thickness / max(Clear.x, 0.01) * 1.6);
            float grazing = pow(1.0 - saturate(dot(m.Normal, m.View)), 5.0);
            float edge = saturate(thickness / 0.04);
            o.BaseColor = lerp(Shallow.rgb, Deep.rgb, saturate(thickness / max(Clear.x * 1.5, 0.01))) * hidden * edge;
            o.Opacity = saturate(hidden + grazing * 0.98) * edge;
            o.Roughness = 0.06;
            o.Specular = 0.25 * edge;
            o.Refraction = 0.25 * saturate(thickness);
        }

        """;
}
