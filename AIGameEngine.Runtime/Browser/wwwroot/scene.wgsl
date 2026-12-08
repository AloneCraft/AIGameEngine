struct ObjectData {
    pose: mat4x4f, color: vec4f, lens: vec4f,
    gridPose: mat4x4f, grid: vec4f, gridColor: vec4f, subGridColor: vec4f,
    towardLightAndAmbient: vec4f, sun: vec4f, material: vec4f,
    // rgb: 画面の光の単位の発光（nit に換算係数と露出を掛けた値）。発光の画像の線形の色を掛ける。
    emissive: vec4f,
}
@group(0) @binding(0) var<uniform> obj: ObjectData;
struct ShadowData { eyeToLight: mat4x4f, settings: vec4f, ambient: vec4f, lowerAmbient: vec4f, worldUp: vec4f }
@group(1) @binding(0) var<uniform> shadow: ShadowData;
@group(1) @binding(1) var shadowMap: texture_depth_2d;
@group(1) @binding(2) var shadowSampler: sampler_comparison;
struct VirtualShadowData {
    eyeToWindow:mat4x4f, settings:vec4f, texels:vec4f, slots:array<vec4u,9>,
    eyeToDetail:mat4x4f, detailSlots:array<vec4u,4>,
}
@group(1) @binding(3) var<uniform> virtualShadow:VirtualShadowData;
@group(1) @binding(4) var virtualAtlas:texture_depth_2d;
@group(1) @binding(5) var<storage,read> localLights:array<vec4f>;
@group(1) @binding(6) var localShadowAtlas:texture_depth_2d;
@group(2) @binding(0) var receiverDepth:texture_depth_2d;
// x: intensity, y: radius in meters
@group(2) @binding(1) var<uniform> occlusion:vec4f;
struct GeometryFog { settings:vec4f, colorAndExposure:vec4f }
@group(2) @binding(2) var<uniform> geometryFog:GeometryFog;
@group(2) @binding(3) var<storage,read> geometrySkyAmbient:array<vec4f,1>;
@group(2) @binding(4) var<storage,read> indirectLight:array<vec4f>;
@group(2) @binding(5) var<storage,read> surfaceSkyAtlas:array<vec4f>;
// 面の素材。UV と接線を分けて、スキニングと影の頂点バッファを同じ形式のまま共有する。画像を持たない描画は長さ 1 以下の空の配列を受け取る。
// 基本色と発光は sRGB の画像として読むので、標本は線形の値になる。法線と metallic・粗さ（G が粗さ、B が metallic）はそのままの値として読む。
@group(3) @binding(0) var<storage,read> surfaceUvs:array<vec2f>;
// xyz: 接線（物体の空間、スキニングした描画では変形後）、w: 従法線の符号。
@group(3) @binding(1) var<storage,read> surfaceTangents:array<vec4f>;
@group(3) @binding(2) var baseColorTexture:texture_2d<f32>;
@group(3) @binding(3) var normalTexture:texture_2d<f32>;
@group(3) @binding(4) var metallicRoughnessTexture:texture_2d<f32>;
@group(3) @binding(5) var emissiveTexture:texture_2d<f32>;
@group(3) @binding(6) var surfaceSampler:sampler;
fn hasSurface() -> bool { return arrayLength(&surfaceUvs)>1u; }
fn indirectIllumination(eye:vec3f,normal:vec3f) -> vec4f {
    let settings=indirectLight[4];
    if(settings.w<=0.||dot(normal,normal)==0.){return vec4f(0,0,0,1);}
    let toGrid=mat4x4f(indirectLight[0],indirectLight[1],indirectLight[2],indirectLight[3]);
    let query=(toGrid*vec4f(eye,1)).xyz;
    let extent=settings.xyz-vec3f(1);
    if(query.x<0.||query.z<0.||any(query>extent)){return vec4f(0,0,0,1);}
    let up=indirectLight[6];
    let n=normalize(mat3x3f(indirectLight[5].xyz,up.xyz,indirectLight[7].xyz)*normal);
    let floorLimit=up.w+min(1e-5,up.w*.001);
    if(query.y<0.&&(n.y<=0.||query.y< -floorLimit)){return vec4f(0,0,0,1);}
    let point=vec3f(query.x,max(query.y,0.),query.z);
    let dimensions=vec3u(settings.xyz);
    let cell=min(vec3u(point),dimensions-vec3u(2));
    let fraction=point-vec3f(cell);
    var light=vec3f(0);
    var obscurance=0.;
    for(var z=0u;z<2u;z++){
        for(var y=0u;y<2u;y++){
            for(var x=0u;x<2u;x++){
                let offset=vec3u(x,y,z);
                let probe=cell+offset;
                let index=8u+4u*((probe.z*dimensions.y+probe.y)*dimensions.x+probe.x);
                let weights=select(vec3f(1)-fraction,fraction,offset!=vec3u(0));
                let mean=indirectLight[index];
                let directional=n.x*indirectLight[index+1u]+n.y*indirectLight[index+2u]+n.z*indirectLight[index+3u];
                let weight=weights.x*weights.y*weights.z;
                light+=max(mean.xyz+directional.xyz,vec3f(0))*weight;
                obscurance+=clamp(mean.w-1.+directional.w,0.,1.)*weight;
            }
        }
    }
    return vec4f(settings.w*light,1.-obscurance);
}
fn surfaceSkyVisibility(eye:vec3f,normal:vec3f) -> f32 {
    let header=surfaceSkyAtlas[0];
    let settings=indirectLight[4];
    if(header.w<1.||settings.w<=0.||dot(normal,normal)==0.){return 1.;}
    let axes=mat3x3f(indirectLight[5].xyz,indirectLight[6].xyz,indirectLight[7].xyz);
    if(normalize(axes*normal).y<.98){return 1.;}
    let r=indirectLight[0]; let u=indirectLight[1]; let f=indirectLight[2];
    let scale=vec3f(length(vec3f(r.x,u.x,f.x)),length(vec3f(r.y,u.y,f.y)),length(vec3f(r.z,u.z,f.z)));
    if(!all(scale>vec3f(0.))){return 1.;}
    let grid=(mat4x4f(r,u,f,indirectLight[3])*vec4f(eye,1.)).xyz;
    let local=(grid-.5*(settings.xyz-vec3f(1.)))/scale;
    let at=(local.xz-header.xx)/header.y;
    if(!all(at>=vec2f(0.))||!all(at<=header.zz-vec2f(1.))){return 1.;}
    let cell=min(vec2u(at),vec2u(u32(header.z)-2u));
    let fraction=at-vec2f(cell);
    var total=0.; var visibility=0.;
    for(var z=0u;z<2u;z++){
        for(var x=0u;x<2u;x++){
            let weight=select(1.-fraction.x,fraction.x,x!=0u)*select(1.-fraction.y,fraction.y,z!=0u);
            let start=1u+((cell.y+z)*u32(header.z)+cell.x+x)*u32(header.w);
            var nearest=.08;
            var sampleVisibility=1.;
            var found=false;
            for(var layer=0u;layer<u32(header.w);layer++){
                let sample=surfaceSkyAtlas[start+layer];
                if(sample.w==0.){break;}
                let distance=abs(sample.x-local.y);
                if(distance<=nearest){nearest=distance;sampleVisibility=sample.y;found=true;}
            }
            if(found){total+=weight;visibility+=weight*sampleVisibility;}
        }
    }
    if(total>0.){return visibility/total;}
    return 1.;
}
fn shadowDepth(depth:f32) -> f32 { return log2(1+clamp(depth,0,1)); }
fn localPointFace(direction:vec3f) -> u32 {
    let a=abs(direction);
    if(a.x>=a.y&&a.x>=a.z){return select(1u,0u,direction.x>=0.);}
    if(a.y>=a.z){return select(3u,2u,direction.y>=0.);}
    return select(5u,4u,direction.z>=0.);
}
fn localVisibility(eye:vec3f,eyeDx:vec3f,eyeDy:vec3f,face:u32,bias:f32) -> f32 {
    let frame=localLights[0];
    let base=u32(frame.y)+face*4u;
    let projection=mat4x4f(localLights[base],localLights[base+1u],localLights[base+2u],localLights[base+3u]);
    let clip=projection*vec4f(eye,1.);
    if(clip.w<=0.){return 1.;}
    let ndc=clip.xyz/clip.w;
    let uv=ndc.xy*vec2f(.5,-.5)+.5;
    if(any(uv<vec2f(0))||any(uv>vec2f(1))||ndc.z<=0.||ndc.z>=1.){return 1.;}
    let side=u32(frame.w);
    let address=uv*frame.w;
    let page=min(vec2u(address),vec2u(side-1u));
    let rect=localLights[u32(frame.z)+face*side*side+page.y*side+page.x];
    if(rect.x<=0.){return 1.;}
    let atlasUv=rect.zw+(address-vec2f(page))*rect.xy;
    let texel=1./vec2f(textureDimensions(localShadowAtlas));
    let dx=projection*vec4f(eyeDx,0.);
    let dy=projection*vec4f(eyeDy,0.);
    let receiverBias=depthSlope(dx.xyz-ndc*dx.w,dy.xyz-ndc*dy.w,3.*texel/(frame.w*rect.xy));
    let reference=shadowDepth(ndc.z-max(bias,receiverBias));
    var visibility=0.;
    for(var y=-1;y<=1;y++){
        for(var x=-1;x<=1;x++){
            visibility+=textureSampleCompareLevel(localShadowAtlas,shadowSampler,atlasUv+vec2f(f32(x),f32(y))*texel,reference);
        }
    }
    return visibility/9.;
}
fn localIrradiance(eye:vec3f,eyeDx:vec3f,eyeDy:vec3f,normal:vec3f) -> vec3f {
    var result=vec3f(0.);
    for(var i=0u;i<u32(localLights[0].x);i++){
        let base=1u+i*4u;
        let position=localLights[base];
        let direction=localLights[base+1u];
        let color=localLights[base+2u];
        let shadowData=localLights[base+3u];
        let delta=position.xyz-eye;
        let distanceSquared=dot(delta,delta);
        if(distanceSquared<=1e-8||distanceSquared>=position.w*position.w){continue;}
        let l=delta*inverseSqrt(distanceSquared);
        let cosine=max(dot(normal,l),0.);
        if(cosine<=0.){continue;}
        let spot=shadowData.x>0.;
        var angular=1.;
        if(spot){
            let cone=dot(direction.xyz,-l);
            angular=clamp((cone-color.w)/max(direction.w-color.w,1e-5),0.,1.);
            angular*=angular;
            if(angular==0.){continue;}
        }
        let ratio=distanceSquared/(position.w*position.w);
        let fade=1.-ratio*ratio;
        var visibility=1.;
        if(shadowData.y>=0.){
            let face=u32(shadowData.y)+select(localPointFace(-delta),0u,spot);
            visibility=localVisibility(eye,eyeDx,eyeDy,face,shadowData.z);
        }
        result+=color.rgb*(cosine*angular*fade*fade*visibility/max(distanceSquared,1e-4));
    }
    return result;
}
@vertex fn shadow_vertex(@location(0) point:vec3f) -> @builtin(position) vec4f {
    return shadow.eyeToLight*obj.pose*vec4f(point,1);
}
@fragment fn shadow_fragment(@builtin(position) point:vec4f) -> @builtin(frag_depth) f32 {
    return shadowDepth(point.z);
}
struct Raster {
    @builtin(position) clip:vec4f, @location(0) eye:vec3f, @location(2) gridPoint:vec3f,
    @location(3) coarse:vec3f, @location(4) fine:vec3f, @location(5) detail:vec3f, @location(6) normal:vec3f,
    @location(7) uv:vec2f, @location(8) tangent:vec4f,
}
fn transformNormal(pose:mat4x4f,normal:vec3f) -> vec3f {
    let x=pose[0].xyz;
    let y=pose[1].xyz;
    let z=pose[2].xyz;
    // 逆転置を余因子で求める。正規化するので行列式は符号だけを使う。
    let yz=cross(y,z);
    let transformed=normal.x*yz+normal.y*cross(z,x)+normal.z*cross(x,y);
    let magnitude=length(transformed);
    if(magnitude==0.) { return vec3f(0.); }
    return transformed*(select(1.,-1.,dot(x,yz)<0.)/magnitude);
}
@vertex fn vertex(@location(0) point: vec3f, @location(1) normal: vec3f,@builtin(vertex_index) index:u32) -> Raster {
    let eye=(obj.pose*vec4f(point,1)).xyz;
    let n=transformNormal(obj.pose,normal);
    let objectTangent=surfaceTangents[min(index,arrayLength(&surfaceTangents)-1u)];
    // 接線は面に沿った向きなので、法線と違い姿勢の行列をそのまま掛ける。
    let tangent=vec4f((obj.pose*vec4f(objectTangent.xyz,0)).xyz,objectTangent.w);
    return Raster(vec4f(eye.xy*obj.lens.xy,eye.z-obj.lens.z,eye.z),eye,
        (obj.gridPose*vec4f(point,1)).xyz,
        (shadow.eyeToLight*vec4f(eye,1)).xyz,(virtualShadow.eyeToWindow*vec4f(eye,1)).xyz,
        (virtualShadow.eyeToDetail*vec4f(eye,1)).xyz,n,surfaceUvs[min(index,arrayLength(&surfaceUvs)-1u)],tangent);
}
fn sceneRadius(eye:vec3f) -> f32 {
    let largest=max(max(abs(eye.x),abs(eye.y)),abs(eye.z));
    // 遠距離では length の二乗和が単精度の範囲を超える。
    if(largest>1e18){
        return largest*length(eye/largest);
    }
    return length(eye);
}
fn sceneDepth(radius:f32) -> f32 {
    return log2(1.+radius)/log2(1.+obj.lens.w);
}
struct DepthReceiver { @builtin(position) clip:vec4f, @location(0) eye:vec3f }
@vertex fn receiver_vertex(@location(0) point:vec3f) -> DepthReceiver {
    let eye=(obj.pose*vec4f(point,1)).xyz;
    return DepthReceiver(vec4f(eye.xy*obj.lens.xy,eye.z-obj.lens.z,eye.z),eye);
}
@fragment fn receiver_fragment(input:DepthReceiver) -> @builtin(frag_depth) f32 {
    let depth=sceneDepth(sceneRadius(input.eye));
    if(depth>1.){discard;}
    return depth;
}
fn ambientVisibility(eye:vec3f,normal:vec3f) -> f32 {
    if(occlusion.x==0.||dot(normal,normal)==0.){return 1.;}
    let radius=occlusion.y;
    let unitNormal=normalize(normal);
    let directions=array<vec2f,8>(
        vec2f(1,0),vec2f(.707,.707),vec2f(0,1),vec2f(-.707,.707),
        vec2f(-1,0),vec2f(-.707,-.707),vec2f(0,-1),vec2f(.707,-.707));
    let dims=vec2f(textureDimensions(receiverDepth));
    let uv=eye.xy*obj.lens.xy/eye.z*vec2f(.5,-.5)+.5;
    let scale=.5*radius*obj.lens.xy/eye.z;
    let depthRange=log2(1.+obj.lens.w);
    var obscurance=0.;
    for(var i=0;i<8;i++){
        var horizon=0.;
        for(var step=1;step<=3;step++){
            let coord=uv+directions[i]*scale*(f32(step)/3.);
            if(any(coord<vec2f(0))||any(coord>=vec2f(1))){continue;}
            let pixel=vec2i(coord*dims);
            let encoded=textureLoad(receiverDepth,pixel,0);
            if(encoded>=1.){continue;}
            let ndc=(vec2f(pixel)+.5)/dims*vec2f(2,-2)+vec2f(-1,1);
            let ray=normalize(vec3f(ndc/obj.lens.xy,1.));
            let samplePoint=ray*(exp2(encoded*depthRange)-1.);
            let delta=samplePoint-eye;
            let distance=length(delta);
            if(distance<=radius*.02||distance>=radius){continue;}
            let direction=dot(unitNormal,delta/distance);
            let contribution=clamp((direction-.12)/.88,0.,1.)*(1.-distance/radius);
            horizon=max(horizon,contribution);
        }
        obscurance+=horizon;
    }
    return 1.-occlusion.x*obscurance/8.;
}
fn gridLine(point:vec2f,width:vec2f,halfLine:f32) -> f32 {
    let footprint=max(width,vec2f(.000001));
    let center=fract(point+.5)-.5;
    let lower=max(center-.5*footprint,vec2f(-halfLine));
    let upper=min(center+.5*footprint,vec2f(halfLine));
    let covered=clamp((upper-lower)/footprint,vec2f(0),vec2f(1));
    let line=mix(covered,vec2f(2*halfLine),smoothstep(vec2f(.5),vec2f(1),footprint));
    return line.x+line.y-line.x*line.y;
}
struct Pixel { @location(0) color:vec4f, @builtin(frag_depth) depth:f32 }
fn depthSlope(dx:vec3f,dy:vec3f,texel:vec2f) -> f32 {
    let determinant=dx.x*dy.y-dx.y*dy.x;
    let gradient=vec2f(dx.z*dy.y-dx.y*dy.z,dx.x*dy.z-dx.z*dy.x);
    return dot(abs(gradient),texel)/max(abs(determinant),1e-12);
}
fn residentSlot(p:vec3f,side:f32,bias:f32,detail:bool) -> u32 {
    let page=(p.xy*.5+.5)*side;
    if(bias<0 || any(page<vec2f(0)) || any(page>=vec2f(side)) || p.z<0 || p.z>1){return 0u;}
    let cell=vec2u(page);
    let index=cell.y*u32(side)+cell.x;
    if(detail){return virtualShadow.detailSlots[index/4u][index%4u];}
    return virtualShadow.slots[index/4u][index%4u];
}
fn hasDetailPage(cell:vec2i,side:i32) -> bool {
    if(any(cell<vec2i(0)) || any(cell>=vec2i(side))){return false;}
    let index=u32(cell.y*side+cell.x);
    return virtualShadow.detailSlots[index/4u][index%4u]!=0u;
}
fn detailWeight(p:vec3f,side:f32) -> f32 {
    let page=(p.xy*.5+.5)*side;
    let cell=vec2i(page);
    let lo=fract(page)*virtualShadow.texels.y;
    let hi=vec2f(virtualShadow.texels.y)-lo;
    var distance=2.;
    if(lo.x<distance && !hasDetailPage(cell+vec2i(-1,0),i32(side))){distance=lo.x;}
    if(hi.x<distance && !hasDetailPage(cell+vec2i(1,0),i32(side))){distance=hi.x;}
    if(lo.y<distance && !hasDetailPage(cell+vec2i(0,-1),i32(side))){distance=lo.y;}
    if(hi.y<distance && !hasDetailPage(cell+vec2i(0,1),i32(side))){distance=hi.y;}
    return smoothstep(0.,2.,distance);
}
fn sampleVirtual(slot:u32,p:vec3f,dx:vec3f,dy:vec3f,side:f32,bias:f32) -> f32 {
    let physicalSide=u32(virtualShadow.settings.z);
    let tile=vec2f(f32((slot-1u)%physicalSide),f32((slot-1u)/physicalSide))*virtualShadow.settings.w;
    let fraction=fract((p.xy*.5+.5)*side);
    let offset=vec2f(fraction.x,1.-fraction.y)*virtualShadow.texels.y+virtualShadow.texels.x;
    let uv=(tile+offset)/vec2f(textureDimensions(virtualAtlas));
    let slope=depthSlope(dx,dy,vec2f(2./(side*virtualShadow.texels.y)));
    return textureSampleCompareLevel(virtualAtlas,shadowSampler,uv,shadowDepth(p.z-max(bias,slope)));
}
// 一様な環境光に対する鏡面反射の割合（Karis の解析的な近似）。f0 は垂直に見たときの反射率。
fn environmentSpecular(f0:vec3f,roughness:f32,nDotV:f32) -> vec3f {
    let r=roughness*vec4f(-1.,-.0275,-.572,.022)+vec4f(1.,.0425,1.04,-.04);
    let a004=min(r.x*r.x,exp2(-9.28*nDotV))*r.x+r.y;
    let ab=vec2f(-1.04,1.04)*a004+r.zw;
    return f0*ab.x+ab.y;
}
// obj.sun はランバートの 1/pi を含む。鏡面項はその単位に合わせて返す。
fn directionalResponse(base:vec3f,normal:vec3f,eye:vec3f,towardLight:vec3f,nDotL:f32,surfaceRoughness:f32,surfaceMetallic:f32) -> vec3f {
    let view=-eye*inverseSqrt(max(dot(eye,eye),1e-10));
    let halfVector=view+towardLight;
    let halfDirection=halfVector*inverseSqrt(max(dot(halfVector,halfVector),1e-10));
    let nDotV=clamp(dot(normal,view),0.,1.)+1e-4;
    let nDotH=clamp(dot(normal,halfDirection),0.,1.);
    let vDotH=clamp(dot(view,halfDirection),0.,1.);
    let roughness=clamp(surfaceRoughness,.045,1.);
    let metallic=clamp(surfaceMetallic,0.,1.);
    let roughness2=roughness*roughness;
    let alpha2=roughness2*roughness2;
    let nDotH2=nDotH*nDotH;
    let distributionDenominator=(1.-nDotH2)+alpha2*nDotH2;
    let distribution=alpha2/(distributionDenominator*distributionDenominator);
    let viewVisibility=nDotL*sqrt(mix(nDotV*nDotV,1.,alpha2));
    let lightVisibility=nDotV*sqrt(mix(nDotL*nDotL,1.,alpha2));
    let smith=.5/max(viewVisibility+lightVisibility,1e-5);
    let f0=mix(vec3f(.04),base,metallic);
    let fresnel=f0+(vec3f(1.)-f0)*pow(1.-vDotH,5.);
    let diffuse=(vec3f(1.)-fresnel)*(1.-metallic)*base;
    return diffuse+fresnel*(distribution*smith);
}
@fragment fn fragment(input:Raster) -> Pixel {
    var color=obj.color.rgb;
    var roughness=obj.material.x;
    var metallic=obj.material.y;
    var emission=obj.emissive.rgb;
    var normal=vec3f(0.);
    if(dot(input.normal,input.normal)>0.){normal=normalize(input.normal);}
    let uvDx=dpdx(input.uv);
    let uvDy=dpdy(input.uv);
    // 素材の有無は描画ごとに一様なので、微分は一様な制御の流れのまま使える。
    if(hasSurface()){
        color*=textureSampleGrad(baseColorTexture,surfaceSampler,input.uv,uvDx,uvDy).rgb;
        let packed=textureSampleGrad(metallicRoughnessTexture,surfaceSampler,input.uv,uvDx,uvDy);
        roughness*=packed.g;
        metallic*=packed.b;
        emission*=textureSampleGrad(emissiveTexture,surfaceSampler,input.uv,uvDx,uvDy).rgb;
        let normalSample=textureSampleGrad(normalTexture,surfaceSampler,input.uv,uvDx,uvDy).rgb*2.-1.;
        // Windows の描画器と同じく、頂点の法線へ直交させた接線と符号付きの従法線で接空間を作る。接線が潰れた頂点は法線の画像を使わない。
        let tangent=input.tangent.xyz-normal*dot(normal,input.tangent.xyz);
        if(dot(normal,normal)>0. && dot(tangent,tangent)>1e-12 && dot(normalSample,normalSample)>0.){
            let t=normalize(tangent);
            let b=cross(normal,t)*select(-1.,1.,input.tangent.w>=0.);
            normal=normalize(mat3x3f(t,b,normal)*normalize(normalSample));
        }
    }
    // The grid flag is uniform for the draw, so derivatives stay in uniform control flow.
    if(obj.grid.x>0){
        let point=input.gridPoint/max(obj.grid.x,.001);
        let normal=abs(cross(dpdx(point),dpdy(point)));
        let widths=fwidth(point);
        let alongX=normal.x>=normal.y && normal.x>=normal.z;
        let alongY=normal.y>normal.x && normal.y>=normal.z;
        let plane=select(select(point.xy,point.yz,alongX),point.xz,alongY);
        let width=select(select(widths.xy,widths.yz,alongX),widths.xz,alongY);
        let divisions=max(obj.grid.y,1);
        let sub=gridLine(plane*divisions,width*divisions,obj.grid.z);
        let main=gridLine(plane,width,obj.grid.z);
        color=mix(mix(color,obj.subGridColor.rgb,sub),obj.gridColor.rgb,main);
    }
    let distance=sceneRadius(input.eye);
    let z=sceneDepth(distance);
    let projected=input.coarse;
    let fine=input.fine;
    let coarseDx=dpdx(projected);
    let coarseDy=dpdy(projected);
    let fineDx=dpdx(fine);
    let fineDy=dpdy(fine);
    let detailDx=dpdx(input.detail);
    let detailDy=dpdy(input.detail);
    let eyeDx=dpdx(input.eye);
    let eyeDy=dpdy(input.eye);
    if(z>1.) {discard;}
    var environmentIrradiance=shadow.ambient.rgb;
    if(dot(normal,normal)>0.){
        let upperWeight=.5+.5*clamp(dot(normal,shadow.worldUp.xyz),-1.,1.);
        environmentIrradiance=mix(shadow.lowerAmbient.rgb,shadow.ambient.rgb,upperWeight);
    }
    let directionalCosine=max(dot(normal,obj.towardLightAndAmbient.xyz),0.);
    var visibility=1.;
    if(shadow.settings.x>=0 && directionalCosine>0.){
        let detailSide=virtualShadow.texels.w;
        let detailBias=virtualShadow.texels.z;
        let nearSlot=residentSlot(input.detail,detailSide,detailBias,true);
        var weight=0.;
        var detailVisibility=1.;
        if(nearSlot!=0u){
            weight=detailWeight(input.detail,detailSide);
            if(weight>0.){detailVisibility=sampleVirtual(nearSlot,input.detail,detailDx,detailDy,detailSide,detailBias);}
        }
        if(weight<1.){
            let side=virtualShadow.settings.y;
            let bias=virtualShadow.settings.x;
            let slot=residentSlot(fine,side,bias,false);
            if(slot!=0u){
                visibility=sampleVirtual(slot,fine,fineDx,fineDy,side,bias);
            }else if(all(abs(projected.xy)<vec2f(1)) && projected.z>=0 && projected.z<=1){
                let uv=projected.xy*vec2f(.5,-.5)+.5;
                let slope=depthSlope(coarseDx,coarseDy,2./vec2f(textureDimensions(shadowMap)));
                visibility=textureSampleCompareLevel(shadowMap,shadowSampler,uv,shadowDepth(projected.z-max(shadow.settings.x,slope)));
            }
        }
        visibility=mix(visibility,detailVisibility,weight);
    }
    let indirect=indirectIllumination(input.eye,normal);
    let light=environmentIrradiance*min(ambientVisibility(input.eye,normal),indirect.w)
        *surfaceSkyVisibility(input.eye,normal)+indirect.xyz
        +localIrradiance(input.eye,eyeDx,eyeDy,normal);
    // 金属は拡散反射を持たない（Windows の Lumen のカードと同じ）。環境からの光は、反射の画像を持たないので一様な環境光として鏡面反射も足す。
    let surfaceMetallic=clamp(metallic,0.,1.);
    let view=-input.eye*inverseSqrt(max(dot(input.eye,input.eye),1e-10));
    let specular=environmentSpecular(mix(vec3f(.04),color,surfaceMetallic),clamp(roughness,.045,1.),clamp(dot(normal,view),0.,1.));
    var radiance=(color*(1.-surfaceMetallic)+specular)*light+emission;
    if(directionalCosine>0. && visibility>0.){
        let response=directionalResponse(color,normal,input.eye,obj.towardLightAndAmbient.xyz,directionalCosine,roughness,metallic);
        radiance+=response*obj.sun.rgb*(directionalCosine*visibility);
    }
    let fog=geometryFog.settings;
    if(fog.x>0.){
        let transmission=heightFogTransmission(fog,fog.y*dot(input.eye,shadow.worldUp.xyz),distance);
        let scatter=geometryFog.colorAndExposure.rgb+geometrySkyAmbient[0].rgb*fog.w;
        radiance=mix(scatter*geometryFog.colorAndExposure.w,radiance,transmission);
    }
    return Pixel(vec4f(log2(vec3f(1)+256.*max(radiance,vec3f(0))),1),z);
}
@group(0) @binding(1) var hdr:texture_2d<f32>;
struct EnvironmentData { atmosphere: vec4f, display: vec4f, optics: vec4f, worldUp: vec4f, towardSun: vec4f, worldRight: vec4f }
@group(0) @binding(2) var<uniform> environment:EnvironmentData;
@group(0) @binding(3) var<storage,read> displayExposure:vec4f;
struct ExposureMetering {
    limitsAndSpeeds:vec4f,
    compensationAndDelta:vec4f,
}
struct ExposureBin { count:atomic<u32>, positionSum:atomic<u32> }
@group(0) @binding(4) var<storage,read_write> exposureBins:array<ExposureBin,64>;
@group(0) @binding(5) var<uniform> exposureMetering:ExposureMetering;
@group(0) @binding(6) var<storage,read_write> measuredExposure:vec4f;
var<workgroup> localExposureBins:array<ExposureBin,64>;
// At most 256×256 samples contribute, so the fixed-point sum fits in u32.
const EXPOSURE_POSITION_SCALE=255.;

@compute @workgroup_size(8,8)
fn meterExposure(@builtin(global_invocation_id) id:vec3u,@builtin(local_invocation_index) index:u32) {
    atomicStore(&localExposureBins[index].count,0u);
    atomicStore(&localExposureBins[index].positionSum,0u);
    workgroupBarrier();
    let dimensions=textureDimensions(hdr);
    let grid=min(dimensions,vec2u(256u));
    if(all(id.xy<grid)){
        let point=vec2i((vec2f(id.xy)+.5)*vec2f(dimensions)/vec2f(grid));
        let encoded=textureLoad(hdr,point,0).rgb;
        let linear=max((exp2(encoded)-1.)/256.,vec3f(0));
        let bakedGain=exp2(clamp(exposureMetering.compensationAndDelta.x,-8.,8.));
        let luminance=dot(linear,vec3f(.2126,.7152,.0722))/bakedGain;
        if(luminance>0.){
            let coordinate=clamp((log2(max(luminance,1e-10))+16.)*2.,0.,64.);
            let bin=min(u32(coordinate),63u);
            let position=u32(round((coordinate-f32(bin))*EXPOSURE_POSITION_SCALE));
            atomicAdd(&localExposureBins[bin].count,1u);
            atomicAdd(&localExposureBins[bin].positionSum,position);
        }
    }
    workgroupBarrier();
    let count=atomicLoad(&localExposureBins[index].count);
    if(count>0u){
        atomicAdd(&exposureBins[index].count,count);
        atomicAdd(&exposureBins[index].positionSum,atomicLoad(&localExposureBins[index].positionSum));
    }
}

@compute @workgroup_size(1)
fn adaptExposure() {
    var total=0.;
    for(var i=0u;i<64u;i++){total+=f32(atomicLoad(&exposureBins[i].count));}
    let low=total*.1;
    let high=total*.9;
    var cumulative=0.;
    var weighted=0.;
    var weight=0.;
    for(var i=0u;i<64u;i++){
        let count=f32(atomicLoad(&exposureBins[i].count));
        let end=cumulative+count;
        let inside=max(0.,min(end,high)-max(cumulative,low));
        if(inside>0.){
            let position=f32(atomicLoad(&exposureBins[i].positionSum))/(count*EXPOSURE_POSITION_SCALE);
            weighted+=inside*(-16.+(f32(i)+position)*.5);
        }
        weight+=inside;
        cumulative=end;
    }
    if(weight<=0.){return;}
    let settings=exposureMetering.limitsAndSpeeds;
    // log2(1 / (0.18 * 1.2)) により測光輝度を露出後の中間灰に合わせる。
    let targetEv=clamp(weighted/weight+2.2108967825,settings.x,settings.y);
    var ev=targetEv;
    if(measuredExposure.z>0.){
        let speed=select(settings.w,settings.z,targetEv>measuredExposure.x);
        ev=mix(measuredExposure.x,targetEv,1.-exp(-speed*exposureMetering.compensationAndDelta.y));
    }
    let compensation=exposureMetering.compensationAndDelta.x;
    let stops=clamp(compensation-clamp(compensation,-8.,8.)-ev,-80.,80.);
    measuredExposure=vec4f(ev,exp2(stops)/1.2,1.,0.);
}
@vertex fn screen(@builtin(vertex_index) i:u32) -> @builtin(position) vec4f {
    let p=vec2f(f32((i<<1u)&2u),f32(i&2u));
    // Shadow tiles clear to the far plane. Sky and display only use the screen position.
    return vec4f(p*2.-1.,1.,1.);
}
@fragment fn display(@builtin(position) point:vec4f) -> @location(0) vec4f {
    let encoded=textureLoad(hdr,vec2i(point.xy),0);
    let extent=environment.display.zw;
    let offset=2*point.xy-extent;
    let intensity=environment.optics.x;
    let attenuation=1.+2.*intensity*intensity*dot(offset,offset)/dot(extent,extent);
    let c=((exp2(encoded.rgb)-1.)/256.)*displayExposure.y/(attenuation*attenuation);
    if(encoded.a<.5 && environment.atmosphere.w>0){
        return vec4f(linearToSrgb(log2(1+c)),1);
    }
    if(encoded.a>.5 && environment.display.x>0){
        return vec4f(linearToSrgb(unrealFilmic(c)),1);
    }
    return vec4f(pow(c/(1.+c),vec3f(1./2.2)),1.);
}
fn heightFogTransmission(fog:vec4f, rayFalloff:f32, distance:f32) -> f32 {
    let falloff=max(-127.,rayFalloff);
    let integral=select(.69314718,(1.-exp2(-falloff))/falloff,abs(falloff)>1e-4);
    return max(1.-fog.z,exp2(-fog.x*integral*distance));
}
@fragment fn sky(@builtin(position) point:vec4f) -> @location(0) vec4f {
    let size=environment.display.zw;
    let ray=(2*point.xy/size-1)*vec2f(size.x/size.y,-1)*environment.display.y;
    var radiance=environment.atmosphere.xyz/(1+dot(ray,ray));
    if(environment.optics.y>0.){
        let direction=normalize(vec3f(ray,1.));
        let up=dot(direction,environment.worldUp.xyz);
        let viewHorizontal=direction-up*environment.worldUp.xyz;
        let sunHorizontal=environment.towardSun.xyz-environment.towardSun.w*environment.worldUp.xyz;
        let horizontalLength=length(viewHorizontal)*length(sunHorizontal);
        let azimuthCos=dot(viewHorizontal,sunHorizontal)/max(horizontalLength,1e-6);
        radiance=sampleSkyView(up,azimuthCos);
        radiance=cloudRadiance(direction,radiance);
        var remaining=1.;
        if(skySettings.fog.x>0.){remaining=heightFogTransmission(skySettings.fog,skySettings.fog.y*up*1e6,1e6);}
        radiance=mix(skySettings.fogColorAndExposure.rgb+skyAmbient[0].rgb*skySettings.fog.w,radiance,remaining);
        radiance*=skySettings.fogColorAndExposure.w;
    }
    return vec4f(log2(vec3f(1)+256*radiance),0);
}

struct SkySettings {
    planet:vec4f, rayleigh:vec4f, mie:vec4f, absorption:vec4f, ozone:vec4f,
    ground:vec4f, sun:vec4f, fog:vec4f, fogColorAndExposure:vec4f,
    cloudLayer:vec4f, cloudTrace:vec4f, cloudOrigin:vec4f, cloudAlbedo:vec4f,
}
@group(0) @binding(7) var<uniform> skySettings:SkySettings;
@group(0) @binding(8) var<storage,read_write> skyMultiple:array<vec4f,33>;
@group(0) @binding(10) var<storage,read_write> skyViewWrite:array<vec4f,3072>;
@group(0) @binding(11) var<storage,read> skyView:array<vec4f,3072>;
@group(0) @binding(12) var<storage,read_write> skyAmbientWrite:array<vec4f,1>;
@group(0) @binding(13) var<storage,read> skyAmbient:array<vec4f,1>;

const SKY_PI=3.14159265;
const SKY_WIDTH=64u;
const SKY_HEIGHT=48u;

fn cloudRadiance(eye:vec3f,background:vec3f) -> vec3f {
    let right=environment.worldRight.xyz;
    let up=environment.worldUp.xyz;
    let ray=vec3f(dot(right,eye),dot(up,eye),dot(cross(right,up),eye));
    return traceCloudLayer(ray,background,skySettings.planet.z,environment.towardSun.w,
        dot(eye,environment.towardSun.xyz),skySettings.sun.rgb,skyAmbient[0].rgb,
        skySettings.cloudLayer,skySettings.cloudTrace,skySettings.cloudOrigin,skySettings.cloudAlbedo);
}

struct Air { rayleigh:vec3f, mie:vec3f, extinction:vec3f }
fn airAt(position:vec3f) -> Air {
    let height=max(0.,length(position)-skySettings.planet.x);
    let rayleigh=skySettings.rayleigh.rgb*exp(-height/skySettings.rayleigh.w);
    let mieDensity=exp(-height/skySettings.mie.w);
    let mie=skySettings.mie.rgb*mieDensity;
    let ozoneDensity=max(0.,1.-2.*abs(height-skySettings.ozone.w)/skySettings.ground.w);
    return Air(rayleigh,mie,rayleigh+mie+skySettings.absorption.rgb*mieDensity+skySettings.ozone.rgb*ozoneDensity);
}

// First and last distances in the atmosphere, measured in kilometres.
struct AirSegment { begin:f32, end:f32, ground:bool }
fn airSegment(origin:vec3f,direction:vec3f) -> AirSegment {
    let radius=skySettings.planet.x;
    let upper=radius+skySettings.planet.y;
    let height=length(origin);
    let axis=dot(origin,direction);
    let upperDisc=axis*axis-(height-upper)*(height+upper);
    if(upperDisc<0.){return AirSegment(0.,0.,false);}
    let upperRoot=sqrt(upperDisc);
    let begin=max(0.,-axis-upperRoot);
    let end=max(0.,-axis+upperRoot);
    let lowerDisc=axis*axis-(height-radius)*(height+radius);
    if(axis<0.&&lowerDisc>=0.){
        return AirSegment(begin,max(begin,-axis-sqrt(lowerDisc)),true);
    }
    return AirSegment(begin,end,false);
}
fn sunlightAt(position:vec3f,sunDirection:vec3f) -> vec3f {
    let path=airSegment(position,sunDirection);
    if(path.ground){return vec3f(0.);}
    var opticalDepth=vec3f(0.);
    var previous=path.begin;
    for(var i=1u;i<=12u;i++){
        let ratio=f32(i)/12.;
        let next=mix(path.begin,path.end,ratio*ratio);
        opticalDepth+=airAt(position+sunDirection*(.5*(previous+next))).extinction*(next-previous);
        previous=next;
    }
    return exp(-opticalDepth);
}
fn sunDirection() -> vec3f {
    let up=environment.towardSun.w;
    return vec3f(sqrt(max(0.,1.-up*up)),up,0.);
}
fn multipleAt(height:f32) -> vec3f {
    let position=clamp(height/skySettings.planet.y,0.,1.)*32.;
    let index=min(31u,u32(position));
    return mix(skyMultiple[index].rgb,skyMultiple[index+1u].rgb,position-f32(index));
}
struct Scattering { radiance:vec3f, fraction:vec3f }
fn traceSky(direction:vec3f,altitude:f32,reflectGround:bool,isotropic:bool,includeMultiple:bool) -> Scattering {
    let origin=vec3f(0.,skySettings.planet.x+altitude,0.);
    let solar=sunDirection();
    let path=airSegment(origin,direction);
    let cosine=clamp(dot(direction,solar),-1.,1.);
    let g=skySettings.absorption.w;
    let isotropicPhase=1./(4.*SKY_PI);
    let rayleighPhase=select(3.*(1.+cosine*cosine)/(16.*SKY_PI),isotropicPhase,isotropic);
    let miePhase=select(3.*(1.-g*g)*(1.+cosine*cosine)/(8.*SKY_PI*(2.+g*g)*pow(max(1e-6,1.+g*g-2.*g*cosine),1.5)),isotropicPhase,isotropic);
    var throughput=vec3f(1.);
    var radiance=vec3f(0.);
    var fraction=vec3f(0.);
    let step=(path.end-path.begin)/20.;
    for(var i=0u;i<20u;i++){
        let position=origin+direction*(path.begin+(f32(i)+.5)*step);
        let air=airAt(position);
        let opticalDepth=step*air.extinction;
        let transmission=exp(-opticalDepth);
        let integral=select(vec3f(step),(1.-transmission)/max(air.extinction,vec3f(1e-10)),opticalDepth>vec3f(.0001));
        let scattering=air.rayleigh+air.mie;
        var source=sunlightAt(position,solar)*(air.rayleigh*rayleighPhase+air.mie*miePhase);
        if(includeMultiple){source+=multipleAt(length(position)-skySettings.planet.x)*scattering;}
        radiance+=throughput*source*integral;
        fraction+=throughput*scattering*integral;
        throughput*=transmission;
    }
    if(path.ground&&reflectGround){
        let surface=origin+direction*path.end;
        let normal=normalize(surface);
        radiance+=throughput*sunlightAt(surface+normal*.001,solar)*skySettings.ground.rgb*max(0.,dot(normal,solar))/SKY_PI;
    }
    return Scattering(radiance,fraction);
}
fn sphereSample(index:u32) -> vec3f {
    let up=1.-2.*(f32(index)+.5)/64.;
    let angle=f32(index)*2.39996323;
    return vec3f(cos(angle)*sqrt(1.-up*up),up,sin(angle)*sqrt(1.-up*up));
}
@compute @workgroup_size(8)
fn bakeSkyMultiple(@builtin(global_invocation_id) id:vec3u){
    if(id.x>32u){return;}
    let altitude=max(.001,skySettings.planet.y*f32(id.x)/32.);
    let vertical=skySettings.sun.w>0.;
    let count=select(64u,2u,vertical);
    var radiance=vec3f(0.);
    var fraction=vec3f(0.);
    for(var i=0u;i<count;i++){
        let direction=select(sphereSample(i),vec3f(0.,select(-1.,1.,i==0u),0.),vertical);
        let result=traceSky(direction,altitude,true,true,false);
        radiance+=result.radiance;
        fraction+=result.fraction;
    }
    skyMultiple[id.x]=vec4f(skySettings.planet.w*radiance/max(vec3f(.001*f32(count)),f32(count)-fraction),0.);
}
fn skyHorizon() -> f32 {
    let radius=skySettings.planet.x;
    let height=radius+skySettings.planet.z;
    return -sqrt(clamp(skySettings.planet.z*(height+radius)/(height*height),0.,1.));
}
fn elevationAt(row:f32) -> f32 {
    let horizon=skyHorizon();
    let grid=(row-23.5)/23.5;
    return horizon+select((1.+horizon)*grid*abs(grid),(1.-horizon)*grid*abs(grid),grid>0.);
}
var<workgroup> skyAmbientSamples:array<vec3f,64>;
@compute @workgroup_size(8,8)
fn bakeSkyViewAndAmbient(@builtin(workgroup_id) group:vec3u,
    @builtin(local_invocation_id) local:vec3u,@builtin(local_invocation_index) index:u32){
    let tileColumns=SKY_WIDTH/8u;
    let ambient=group.x==tileColumns*(SKY_HEIGHT/8u);
    var direction:vec3f;
    var altitude:f32;
    var pixel=vec2u(0);
    if(ambient){
        direction=sphereSample(index);
        altitude=min(6.,.5*skySettings.planet.y);
    }else{
        pixel=8u*vec2u(group.x%tileColumns,group.x/tileColumns)+local.xy;
        let up=elevationAt(f32(pixel.y));
        let azimuth=f32(pixel.x)/f32(SKY_WIDTH-1u)*SKY_PI;
        let horizontal=sqrt(max(0.,1.-up*up));
        direction=vec3f(cos(azimuth)*horizontal,up,sin(azimuth)*horizontal);
        altitude=skySettings.planet.z;
    }
    let radiance=traceSky(direction,altitude,!ambient,false,true).radiance*skySettings.sun.rgb;
    // Every invocation in a workgroup chooses the same output. Only the optional final group reduces samples.
    if(!ambient){
        skyViewWrite[pixel.y*SKY_WIDTH+pixel.x]=vec4f(radiance,0.);
        return;
    }
    skyAmbientSamples[index]=radiance;
    workgroupBarrier();
    if(index==0u){
        var sum=vec3f(0.);
        for(var i=0u;i<64u;i++){sum+=skyAmbientSamples[i];}
        skyAmbientWrite[0]=vec4f(sum/64.,0.);
    }
}
fn sampleSkyView(up:f32,azimuthCos:f32) -> vec3f {
    let horizon=skyHorizon();
    let ratio=(up-horizon)/select(1.+horizon,1.-horizon,up>horizon);
    let row=23.5+23.5*sign(ratio)*sqrt(min(1.,abs(ratio)));
    // Keep interpolation on the same side of the planetary horizon.
    let y=select(clamp(row,0.,23.),clamp(row,24.,47.),up>=horizon);
    let x=acos(clamp(azimuthCos,-1.,1.))/SKY_PI*f32(SKY_WIDTH-1u);
    let column=min(SKY_WIDTH-2u,u32(x));
    let first=select(min(22u,u32(y)),min(46u,u32(y)),up>=horizon);
    let row0=first*SKY_WIDTH+column;
    let row1=row0+SKY_WIDTH;
    return mix(mix(skyView[row0].rgb,skyView[row0+1u].rgb,x-f32(column)),
        mix(skyView[row1].rgb,skyView[row1+1u].rgb,x-f32(column)),y-f32(first));
}
fn linearToSrgb(linear:vec3f) -> vec3f {
    return select(1.055*pow(linear,vec3f(1./2.4))-.055,12.92*linear,linear<=vec3f(.0031308));
}
// Studio とゲーム用シェーダーと共通の AP1 フィルム調カーブ。
fn unrealFilmic(linear:vec3f) -> vec3f {
    let toAp1=mat3x3f(vec3f(.6131324224,.0701243808,.0205876575),
        vec3f(.3395380158,.9163940113,.1095745716),vec3f(.047416696,.013451524,.869785404));
    let fromAp1=mat3x3f(vec3f(1.7048586763,-.1300768242,-.0239640729),
        vec3f(-.6217160219,1.1407357748,-.1289755083),vec3f(-.0832993717,-.0105598017,1.1530140189));
    let luminance=vec3f(.2722287168,.6740817658,.0536895174);
    let ap1=toAp1*linear;
    let luma=dot(ap1,luminance);
    let chroma=ap1/max(luma,1e-10)-vec3f(1);
    let expansion=(1-exp2(-4*dot(chroma,chroma)))*(1-exp2(-4*luma*luma));
    // UE の広色域原色を AP1 に変換した列。明るく彩度の高い色ほどこの変換に近づく。
    let wide=mat3x3f(vec3f(1.3702837053,-.0832629592,-.0257467580),
        vec3f(-.3292409064,1.0970272621,-.0986347670),vec3f(-.0637177844,-.0108735443,1.2037379763));
    let expanded=mix(ap1,wide*ap1,expansion);
    // AP1 での既定の青補正。フィルム曲線の前後で対になる変換を行う。
    let working=max(expanded+(expanded.bbb-expanded)*vec3f(.0368163733,.1015235202,0),vec3f(0));
    let color=mix(vec3f(dot(working,luminance)),working,.96);
    let slope=.88;
    let toeScale=.45;
    let shoulderScale=.78;
    let bt=.18/toeScale-1;
    let toeMatch=log(.18)/log(10.)-.5*log((1+bt)/(1-bt))*toeScale/slope;
    let straightMatch=toeScale/slope-toeMatch;
    let shoulderMatch=.26/slope-straightMatch;
    let lc=log(max(color,vec3f(1e-10)))/log(10.);
    let straight=slope*(lc+straightMatch);
    let toe=(2*toeScale)/(1+exp((-2*slope/toeScale)*(lc-toeMatch)));
    let shoulder=1.04-(2*shoulderScale)/(1+exp((2*slope/shoulderScale)*(lc-shoulderMatch)));
    let t=1-clamp((lc-toeMatch)/(shoulderMatch-toeMatch),vec3f(0),vec3f(1));
    let tone=mix(select(straight,toe,lc<vec3f(toeMatch)),select(straight,shoulder,lc>vec3f(shoulderMatch)),(3-2*t)*t*t);
    let film=max(mix(vec3f(dot(tone,luminance)),tone,.93),vec3f(0));
    let restored=film+(film-film.bbb)*vec3f(.0392231289,.1222005744,0);
    return clamp(fromAp1*restored,vec3f(0),vec3f(1));
}
