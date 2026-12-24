// 粒を描く。粒の光と煙を、まず別の画像に集め、最後に 1 度だけ場面の色と合わせる。場面の色は対数で書いてあるので、直接は足せない。
// 集める画像の rgb は足す光、a は後ろの色が通る割合。
struct EffectView {
    view:mat4x4f,lens:vec4f,
    // w: 正投影なら 1
    towardLight:vec4f,
    // w: 光の粒に掛ける明るさ
    sun:vec4f,ambient:vec4f,size:vec4f,
}
@group(0) @binding(0) var<uniform> scene:EffectView;
@group(0) @binding(1) var sceneDepth:texture_depth_2d;
@group(0) @binding(2) var sceneColor:texture_2d<f32>;
@group(0) @binding(3) var gathered:texture_2d<f32>;
struct Sprite {
    @builtin(position) clip:vec4f,@location(0) eye:vec3f,@location(1) corner:vec2f,
    @location(2) @interpolate(flat) color:vec4f,@location(3) @interpolate(flat) sizeAndAngle:vec2f,
}
@vertex fn particle(@builtin(vertex_index) index:u32,@location(0) centerAndSize:vec4f,@location(1) color:vec4f,@location(2) stretchAndAngle:vec4f)->Sprite {
    let corner=index%6u;
    let at=vec2f(select(-1.,1.,corner==1u||corner==2u||corner==4u),select(-1.,1.,corner==2u||corner==4u||corner==5u));
    let size=centerAndSize.w;
    var along=vec2f(0.,1.);
    var reach=size*.5;
    let streak=(scene.view*vec4f(stretchAndAngle.xyz,0.)).xy;
    let streakLength=length(streak);
    if(streakLength>1e-5){
        along=streak/streakLength;
        reach+=streakLength*.5;
    }
    let across=vec2f(along.y,-along.x);
    let eye=(scene.view*vec4f(centerAndSize.xyz,1.)).xyz+vec3f(across*at.x*size*.5+along*at.y*reach,0.);
    var clip=vec4f(eye.xy*scene.lens.xy,eye.z*.5,eye.z);
    if(scene.towardLight.w>0.){clip=vec4f(eye.xy*scene.lens.xy,.5,select(-1.,1.,eye.z>0.));}
    if(color.a<=0.||size<=0.){clip=vec4f(2.,2.,0.,1.);}
    return Sprite(clip,eye,at,color,vec2f(size,stretchAndAngle.w));
}
fn visible(input:Sprite,share:f32)->f32 {
    // 面に刺さった所と、目の前に来た粒は、なめらかに消す。
    let encoded=textureLoad(sceneDepth,vec2i(input.clip.xy),0);
    let reach=select(length(input.eye),input.eye.z,scene.towardLight.w>0.);
    let size=input.sizeAndAngle.x;
    var soft=1.;
    if(encoded<1.){soft=saturate((exp2(encoded*log2(1.+scene.lens.w))-1.-reach)/max(size*share,1e-4));}
    return soft*saturate(reach/max(size,1e-4)*2.-.3);
}
@fragment fn glow(input:Sprite)->@location(0) vec4f {
    let falloff=1.-dot(input.corner,input.corner);
    let soft=visible(input,.1);
    if(falloff<=0.||soft<=0.){discard;}
    return vec4f(input.color.rgb*(input.color.a*falloff*falloff*soft*scene.sun.w),0.);
}
fn puffNoise(at:vec2f)->f32 {
    let cell=floor(at);
    var f=at-cell;
    f=f*f*(3.-2.*f);
    let step=vec2f(127.1,311.7);
    let corners=fract(sin(vec4f(dot(cell,step),dot(cell+vec2f(1.,0.),step),dot(cell+vec2f(0.,1.),step),dot(cell+1.,step)))*43758.5453);
    return mix(mix(corners.x,corners.y,f.x),mix(corners.z,corners.w,f.x),f.y);
}
@fragment fn smoke(input:Sprite)->@location(0) vec4f {
    let falloff=1.-dot(input.corner,input.corner);
    let soft=visible(input,.5);
    if(falloff<=0.||soft<=0.){discard;}
    let angle=input.sizeAndAngle.y;
    let s=sin(angle);
    let c=cos(angle);
    let turned=vec2f(input.corner.x*c-input.corner.y*s,input.corner.x*s+input.corner.y*c);
    let wisp=puffNoise(turned*2.2+angle*17.)*.6+puffNoise(turned*5.1+angle*31.)*.4;
    let amount=saturate(input.color.a*soft*smoothstep(0.,.7,falloff*(.55+.9*wisp)));
    if(amount<=.002){discard;}
    var toward=vec3f(0.,0.,-1.);
    if(scene.towardLight.w<=0.){toward=-normalize(input.eye);}
    let normal=vec3f(input.corner,0.)+toward*sqrt(falloff);
    let wrapped=saturate((dot(normal,scene.towardLight.xyz)+.6)/1.6);
    return vec4f(input.color.rgb*(scene.ambient.rgb+scene.sun.rgb*wrapped)*amount,amount);
}
@vertex fn cover(@builtin(vertex_index) i:u32)->@builtin(position) vec4f {
    return vec4f(vec2f(f32((i<<1)&2),f32(i&2))*2.-1.,0.,1.);
}
@fragment fn combine(@builtin(position) point:vec4f)->@location(0) vec4f {
    let at=vec2i(point.xy);
    let encoded=textureLoad(sceneColor,at,0);
    let extra=textureLoad(gathered,at,0);
    // 何も描いていない所は、1 ビットも変えない。
    if(all(extra==vec4f(0.,0.,0.,1.))){return encoded;}
    let color=(exp2(encoded.rgb)-1.)/256.*extra.a+extra.rgb;
    return vec4f(log2(1.+256.*max(color,vec3f(0.))),encoded.a);
}
