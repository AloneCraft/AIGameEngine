fn cloudHash(cell:vec3f) -> f32 {
    let bits=vec3u(vec3i(cell));
    var h=(bits.x*1597334677u)^(bits.y*3812015801u)^(bits.z*2798796415u);
    h=(h^(h>>16u))*2246822519u;
    return f32(h>>8u)*(1./16777216.);
}

fn cloudNoise(point:vec3f) -> f32 {
    let cell=floor(point);
    let f=fract(point);
    let w=f*f*(3.-2.*f);
    let near=mix(mix(cloudHash(cell),cloudHash(cell+vec3f(1,0,0)),w.x),
        mix(cloudHash(cell+vec3f(0,1,0)),cloudHash(cell+vec3f(1,1,0)),w.x),w.y);
    let far=mix(mix(cloudHash(cell+vec3f(0,0,1)),cloudHash(cell+vec3f(1,0,1)),w.x),
        mix(cloudHash(cell+vec3f(0,1,1)),cloudHash(cell+vec3f(1,1,1)),w.x),w.y);
    return mix(near,far,w.z);
}

// The caller supplies a world-space RUF ray and scene-linear radiance.
fn traceCloudLayer(ray:vec3f,background:vec3f,altitude:f32,sunUp:f32,cosine:f32,
    solarRadiance:vec3f,skyRadiance:vec3f,layer:vec4f,trace:vec4f,originAndPhase:vec4f,albedoAndOcclusion:vec4f) -> vec3f {
    if(layer.z<=0.||abs(ray.y)<1e-4){return background;}
    let roots=(vec2f(layer.x,layer.x+layer.y)-altitude)/ray.y;
    let start=max(0.,min(roots.x,roots.y));
    let end=min(max(roots.x,roots.y),start+trace.y);
    if(end<=start||start>trace.x){return background;}
    let stepKm=(end-start)/12.;
    let origin=vec3f(originAndPhase.x,altitude,originAndPhase.y);
    let frequency=12./trace.z;
    let g=originAndPhase.z;
    let phase=(1.-g*g)/pow(max(.01,1.+g*g-2.*g*cosine),1.5);
    let sunlight=solarRadiance*max(0.,sunUp)*(.018+.025*phase);
    let ambient=skyRadiance*(.5+originAndPhase.w);
    var transmittance=1.;
    var scattered=vec3f(0);
    for(var i=0u;i<12u;i++){
        let p=origin+ray*(start+(f32(i)+.5)*stepKm);
        let height=clamp((p.y-layer.x)/layer.y,0.,1.);
        let body=smoothstep(0.,.2,height)*(1.-smoothstep(.6,1.,height));
        let q=p*frequency*vec3f(1,3,1);
        let noise=.72*cloudNoise(q)+.28*cloudNoise(q*3.);
        let density=max(0.,noise-(.5-layer.w*.5))*body*layer.z;
        let opacity=1.-exp(-1000.*stepKm*density);
        let light=sunlight*(.25+.75*height)+ambient*(1.-albedoAndOcclusion.w*(1.-height));
        scattered+=transmittance*opacity*albedoAndOcclusion.rgb*light;
        transmittance*=1.-opacity;
        if(transmittance<=trace.w){break;}
    }
    return background*transmittance+scattered;
}
