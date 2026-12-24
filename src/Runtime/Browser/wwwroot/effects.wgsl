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
    @location(2) color:vec4f,@location(3) @interpolate(flat) sizeAndAngle:vec2f,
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
// 帯の、この点と次の点の間の板。幅は、帯の向きとカメラの向きの両方に直角に広げる。
@vertex fn ribbon(@builtin(vertex_index) index:u32,@location(0) hereAndSize:vec4f,@location(1) hereColor:vec4f,@location(2) hereAlongAndJoin:vec4f,
    @location(3) nextAndSize:vec4f,@location(4) nextColor:vec4f,@location(5) nextAlong:vec4f)->Sprite {
    let corner=index%6u;
    let side=select(-1.,1.,corner==1u||corner==2u||corner==4u);
    let isNext=corner==2u||corner==4u||corner==5u;
    let size=select(hereAndSize.w,nextAndSize.w,isNext);
    let center=(scene.view*vec4f(select(hereAndSize.xyz,nextAndSize.xyz,isNext),1.)).xyz;
    var toward=vec3f(0.,0.,-1.);
    if(scene.towardLight.w<=0.){toward=-normalize(center);}
    let across=cross((scene.view*vec4f(select(hereAlongAndJoin.xyz,nextAlong.xyz,isNext),0.)).xyz,toward);
    let eye=center+across/max(length(across),1e-20)*side*size*.5;
    var clip=vec4f(eye.xy*scene.lens.xy,eye.z*.5,eye.z);
    if(scene.towardLight.w>0.){clip=vec4f(eye.xy*scene.lens.xy,.5,select(-1.,1.,eye.z>0.));}
    if(hereAlongAndJoin.w<=0.){clip=vec4f(2.,2.,0.,1.);}
    return Sprite(clip,eye,vec2f(side,0.),select(hereColor,nextColor,isNext),vec2f(size,0.));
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
// 煙と炎の箱。箱の奥の面だけを描き、視線をたどる。式は、Windows 版の GasPSMain と同じ。
struct FogBox {
    // w: いちばん熱い所の明るさ
    center:vec4f,size:vec4f,color:vec4f,
    // w: 箱の先頭の目の番号
    counts:vec4u,
}
@group(0) @binding(4) var<uniform> fogPlace:FogBox;
@group(0) @binding(5) var<storage,read> fogCells:array<vec2u>;
struct FogFace {@builtin(position) clip:vec4f,@location(0) at:vec3f,@location(1) @interpolate(flat) outward:vec3f}
@vertex fn fogBox(@builtin(vertex_index) index:u32)->FogFace {
    let face=index/6u;
    let corner=index%6u;
    let across=select(-.5,.5,corner==1u||corner==2u||corner==4u);
    let up=select(-.5,.5,corner==2u||corner==4u||corner==5u);
    let side=select(-.5,.5,(face&1u)!=0u);
    var local=vec3f(across,up,side);
    var outward=vec3f(0.,0.,side);
    if(face/2u==0u){local=vec3f(side,across,up);outward=vec3f(side,0.,0.);}
    if(face/2u==1u){local=vec3f(across,side,up);outward=vec3f(0.,side,0.);}
    let at=fogPlace.center.xyz+local*fogPlace.size.xyz;
    let eye=(scene.view*vec4f(at,1.)).xyz;
    var clip=vec4f(eye.xy*scene.lens.xy,eye.z*.5,eye.z);
    if(scene.towardLight.w>0.){clip=vec4f(eye.xy*scene.lens.xy,.5,1.);}
    return FogFace(clip,at,outward);
}
fn fogAt(place:vec3f)->vec3f {
    let counts=vec3i(fogPlace.counts.xyz);
    let at=clamp(place*vec3f(counts)-.5,vec3f(0.),vec3f(counts-1));
    let cell=vec3i(at);
    let part=at-vec3f(cell);
    var sum=vec3f(0.);
    for(var corner=0;corner<8;corner++){
        let side=vec3i(corner&1,(corner>>1u)&1,corner>>2u);
        let c=min(cell+side,counts-1);
        let weight=mix(1.-part,part,vec3f(side));
        let packed=fogCells[fogPlace.counts.w+u32(c.x+counts.x*(c.y+counts.y*c.z))];
        sum+=vec3f(unpack2x16float(packed.x),unpack2x16float(packed.y).x)*(weight.x*weight.y*weight.z);
    }
    return sum;
}
// 視線が箱の中を通る範囲。奥の面から手前へ戻る長さで、first から span まで。
struct FogPath {ray:vec3f,last:vec3f,back:vec3f,first:f32,span:f32}
fn traceFog(input:FogFace)->FogPath {
    let parallel=scene.towardLight.w>0.;
    var ray=normalize(vec3f(scene.view[0].z,scene.view[1].z,scene.view[2].z));
    if(!parallel){ray=normalize(input.at);}
    let encoded=textureLoad(sceneDepth,vec2i(input.clip.xy),0);
    if(dot(ray,input.outward)<=0.){return FogPath(ray,vec3f(0.),vec3f(0.),0.,0.);}
    // 奥の面から手前へ戻る向きで、箱に入る点を求める。
    let last=(input.at-fogPlace.center.xyz)/fogPlace.size.xyz;
    let back=-ray/fogPlace.size.xyz;
    let inverse=1./select(back,vec3f(1e-7),abs(back)<vec3f(1e-7));
    let leave=max((-.5-last)*inverse,(.5-last)*inverse);
    let ahead=dot(input.at,ray);
    var span=min(leave.x,min(leave.y,leave.z));
    if(!parallel){span=min(span,ahead);}
    var first=0.;
    if(encoded<1.){first=max(ahead-(exp2(encoded*log2(1.+scene.lens.w))-1.),0.);}
    return FogPath(ray,last,back,first,span);
}
@fragment fn fog(input:FogFace)->@location(0) vec4f {
    let path=traceFog(input);
    if(path.span<=path.first){discard;}
    let ray=path.ray;
    let last=path.last;
    let back=path.back;
    let span=path.span;
    let first=path.first;
    let width=(span-first)/64.;
    let noise=fract(52.9829189*fract(dot(input.clip.xy,vec2f(.06711056,.00583715))));
    let cosine=dot((scene.view*vec4f(ray,0.)).xyz,scene.towardLight.xyz);
    let base=max(1.1225-.7*cosine,1e-3);
    let sunColor=scene.sun.rgb*(.8775/(4.*3.14159265*base*sqrt(base))*2.);
    var sum=vec3f(0.);
    var kept=1.;
    // 手前から奥へたどる。
    for(var index=0;index<64;index++){
        let place=last+back*(span-(f32(index)+noise)*width)+.5;
        // 箱の天井と横の面では薄くして、煙が平らに切れて見えないようにする。
        let side=min(place,1.-place);
        let edge=smoothstep(0.,.12,min(min(side.x,side.z),1.-place.y));
        let gas=fogAt(place)*vec3f(edge,edge,1.);
        let passes=exp(-gas.x*width);
        let light=scene.ambient.rgb*(.35+.65*gas.z)+sunColor*gas.z;
        let hot=saturate(gas.y);
        let flame=mix(vec3f(1.,.13,.01),vec3f(1.,.55,.18),smoothstep(.15,.8,hot))*(hot*hot*fogPlace.center.w*scene.sun.w);
        sum+=kept*(fogPlace.color.rgb*light*(1.-passes)+flame*width);
        kept*=passes;
        if(kept<.01){break;}
    }
    return vec4f(sum,1.-kept);
}
// 水の箱。水の量が半分になる所を水面とする。奥の絵は、まげずに透かす。
@fragment fn liquid(input:FogFace)->@location(0) vec4f {
    let path=traceFog(input);
    if(path.span<=path.first){discard;}
    let width=(path.span-path.first)/96.;
    let noise=fract(52.9829189*fract(dot(input.clip.xy,vec2f(.06711056,.00583715))));
    var depth=0.;
    var hit=-1.;
    var wasInside=true;
    for(var index=0;index<96;index++){
        let back=path.span-(f32(index)+noise)*width;
        let inside=fogAt(path.last+path.back*back+.5).x>.5;
        if(inside&&!wasInside&&hit<0.){
            // 最初に水へ入る所を、細かく探す。
            var dry=back+width;
            hit=back;
            for(var halving=0;halving<6;halving++){
                let middle=(dry+hit)*.5;
                if(fogAt(path.last+path.back*middle+.5).x>.5){hit=middle;}else{dry=middle;}
            }
        }
        if(inside){depth+=width;}
        wasInside=inside;
    }
    if(depth<=0.){discard;}
    let opacity=1.-exp(-fogPlace.center.w*depth);
    // 水の中から見ているときは、面がないので、濁りだけを足す。
    if(hit<0.){return vec4f(fogPlace.color.rgb*scene.ambient.rgb*opacity,opacity);}
    let at=path.last+path.back*hit+.5;
    let side=1./vec3f(fogPlace.counts.xyz);
    let slope=vec3f(
        fogAt(at-vec3f(side.x,0.,0.)).x-fogAt(at+vec3f(side.x,0.,0.)).x,
        fogAt(at-vec3f(0.,side.y,0.)).x-fogAt(at+vec3f(0.,side.y,0.)).x,
        fogAt(at-vec3f(0.,0.,side.z)).x-fogAt(at+vec3f(0.,0.,side.z)).x)/(side*fogPlace.size.xyz);
    var normal=normalize(slope-path.ray*1e-5);
    normal=normalize(normal-path.ray*max(.02+dot(normal,path.ray),0.));
    let facing=saturate(-dot(normal,path.ray));
    let fresnel=.02+.98*pow(1.-facing,5.);
    // towardLight は、カメラから見た向き。
    let seen=(scene.view*vec4f(normal,0.)).xyz;
    let halfway=normalize(scene.towardLight.xyz-(scene.view*vec4f(path.ray,0.)).xyz);
    let shine=(.02+.98*pow(1.-saturate(dot(halfway,scene.towardLight.xyz)),5.))*pow(saturate(dot(seen,halfway)),400.)*16.*saturate(dot(seen,scene.towardLight.xyz));
    let light=fogPlace.color.rgb*opacity*(scene.ambient.rgb+scene.sun.rgb*saturate(dot(seen,scene.towardLight.xyz)));
    return vec4f(light*(1.-fresnel)+scene.ambient.rgb*fresnel+scene.sun.rgb*shine*3.14159265,1.-(1.-opacity)*(1.-fresnel));
}
// 粒ごとに置く形。不透明なので、集めずに、場面の色と深度へ直接書く。
struct Solid {@builtin(position) clip:vec4f,@location(0) eye:vec3f,@location(1) normal:vec3f,@location(2) @interpolate(flat) color:vec4f}
fn turnBy(turn:vec4f,value:vec3f)->vec3f {return value+2.*cross(turn.xyz,cross(turn.xyz,value)+turn.w*value);}
@vertex fn mesh(@location(0) centerAndSize:vec4f,@location(1) color:vec4f,@location(2) turn:vec4f,@location(3) point:vec3f,@location(4) normal:vec3f)->Solid {
    let eye=(scene.view*vec4f(centerAndSize.xyz+turnBy(turn,point)*centerAndSize.w,1.)).xyz;
    var clip=vec4f(eye.xy*scene.lens.xy,eye.z-scene.lens.z,eye.z);
    if(scene.towardLight.w>0.){clip=vec4f(eye.xy*scene.lens.xy,select(-1.,.5,eye.z>scene.lens.z),1.);}
    return Solid(clip,eye,(scene.view*vec4f(turnBy(turn,normal),0.)).xyz,color);
}
struct Shaded {@location(0) color:vec4f,@builtin(frag_depth) depth:f32}
@fragment fn solid(input:Solid)->Shaded {
    let parallel=scene.towardLight.w>0.;
    let reach=select(length(input.eye),input.eye.z,parallel);
    var normal=normalize(input.normal);
    if(dot(normal,select(input.eye,vec3f(0.,0.,1.),parallel))>0.){normal=-normal;}
    let light=scene.ambient.rgb+scene.sun.rgb*saturate(dot(normal,scene.towardLight.xyz));
    let color=saturate(input.color.rgb)*light+input.color.rgb*(input.color.a*scene.sun.w);
    return Shaded(vec4f(log2(1.+256.*max(color,vec3f(0.))),1.),log2(1.+reach)/log2(1.+scene.lens.w));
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
