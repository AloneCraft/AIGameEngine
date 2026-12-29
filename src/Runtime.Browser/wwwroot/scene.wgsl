struct ObjectData {
    pose: mat4x4f, color: vec4f, lens: vec4f,
    gridPose: mat4x4f, grid: vec4f, gridColor: vec4f, subGridColor: vec4f,
    // sun.w: 正投影なら 1
    towardLightAndAmbient: vec4f, sun: vec4f,
}
@group(0) @binding(0) var<uniform> obj: ObjectData;
fn parallelView() -> bool { return obj.sun.w>0.; }
fn project(eye:vec3f) -> vec4f {
    if(parallelView()){return vec4f(eye.xy*obj.lens.xy,(eye.z-obj.lens.z)/(2.*obj.lens.w),1.);}
    return vec4f(eye.xy*obj.lens.xy,eye.z-obj.lens.z,eye.z);
}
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
@group(2) @binding(0) var receiverDepth:texture_depth_2d;
// x: intensity, y: radius in meters
@group(2) @binding(1) var<uniform> occlusion:vec4f;
fn shadowDepth(depth:f32) -> f32 { return log2(1+clamp(depth,0,1)); }
@vertex fn shadow_vertex(@location(0) point:vec3f) -> @builtin(position) vec4f {
    return shadow.eyeToLight*obj.pose*vec4f(point,1);
}
@fragment fn shadow_fragment(@builtin(position) point:vec4f) -> @builtin(frag_depth) f32 {
    return shadowDepth(point.z);
}
@vertex fn virtual_clear(@builtin(vertex_index) i:u32) -> @builtin(position) vec4f {
    let p=vec2f(f32((i<<1u)&2u),f32(i&2u))*2.-1.;
    return vec4f(p,1.,1.);
}
struct Raster {
    @builtin(position) clip:vec4f, @location(0) eye:vec3f, @location(1) light:f32, @location(2) gridPoint:vec3f,
    @location(3) coarse:vec3f, @location(4) fine:vec3f, @location(5) detail:vec3f, @location(6) normal:vec3f,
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
@vertex fn vertex(@location(0) point: vec3f, @location(1) normal: vec3f) -> Raster {
    let eye=(obj.pose*vec4f(point,1)).xyz;
    let n=transformNormal(obj.pose,normal);
    return Raster(project(eye),eye,
        max(0.,dot(n,obj.towardLightAndAmbient.xyz)),(obj.gridPose*vec4f(point,1)).xyz,
        (shadow.eyeToLight*vec4f(eye,1)).xyz,(virtualShadow.eyeToWindow*vec4f(eye,1)).xyz,
        (virtualShadow.eyeToDetail*vec4f(eye,1)).xyz,n);
}
fn sceneDepth(eye:vec3f) -> f32 {
    // 正投影では、広い画面の端も同じ奥行きになるよう、カメラの向きに測る。
    if(parallelView()){return log2(1.+max(eye.z,0.))/log2(1.+obj.lens.w);}
    return log2(1.+length(eye))/log2(1.+obj.lens.w);
}
struct DepthReceiver { @builtin(position) clip:vec4f, @location(0) eye:vec3f }
@vertex fn receiver_vertex(@location(0) point:vec3f) -> DepthReceiver {
    let eye=(obj.pose*vec4f(point,1)).xyz;
    return DepthReceiver(project(eye),eye);
}
@fragment fn receiver_fragment(input:DepthReceiver) -> @builtin(frag_depth) f32 {
    let depth=sceneDepth(input.eye);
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
    let across=select(eye.z,1.,parallelView());
    let uv=eye.xy*obj.lens.xy/across*vec2f(.5,-.5)+.5;
    let scale=.5*radius*obj.lens.xy/across;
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
            let depth=exp2(encoded*depthRange)-1.;
            var samplePoint=vec3f(ndc/obj.lens.xy,depth);
            if(!parallelView()){samplePoint=normalize(vec3f(ndc/obj.lens.xy,1.))*depth;}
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
@fragment fn fragment(input:Raster) -> Pixel {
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
    let gridColor=mix(mix(obj.color.rgb,obj.subGridColor.rgb,sub),obj.gridColor.rgb,main);
    let color=select(obj.color.rgb,gridColor,obj.grid.x>0);
    let z=sceneDepth(input.eye);
    let projected=input.coarse;
    let fine=input.fine;
    let coarseDx=dpdx(projected);
    let coarseDy=dpdy(projected);
    let fineDx=dpdx(fine);
    let fineDy=dpdy(fine);
    let detailDx=dpdx(input.detail);
    let detailDy=dpdy(input.detail);
    if(z>1.) {discard;}
    var visibility=1.;
    if(shadow.settings.x>=0 && input.light>0){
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
    var environmentIrradiance=shadow.ambient.rgb;
    if(dot(input.normal,input.normal)>0.){
        let upperWeight=.5+.5*clamp(dot(normalize(input.normal),shadow.worldUp.xyz),-1.,1.);
        environmentIrradiance=mix(shadow.lowerAmbient.rgb,shadow.ambient.rgb,upperWeight);
    }
    let light=environmentIrradiance*ambientVisibility(input.eye,input.normal)+obj.sun.rgb*(input.light*visibility);
    return Pixel(vec4f(log2(vec3f(1)+256.*max(color*light,vec3f(0))),1),z);
}
@group(0) @binding(1) var hdr:texture_2d<f32>;
struct EnvironmentData { atmosphere: vec4f, display: vec4f, pixel: vec4f }
@group(0) @binding(2) var<uniform> environment:EnvironmentData;
@group(0) @binding(3) var<storage,read> displayExposure:vec4f;
struct ExposureMetering {
    limitsAndSpeeds:vec4f,
    // x=補正（段）、y=測った log2 輝度に足して EV100 にする数、z=前回からの秒。
    compensationMeterAndDelta:vec4f,
    // x=これより暗い画素は数えない、y=これより明るい画素はこの輝度として数える（0 なら上限なし）、z=1 なら色の 3 成分の平均を輝度とみなす。
    weighing:vec4f,
}
@group(0) @binding(4) var<storage,read_write> exposureBins:array<atomic<u32>,64>;
@group(0) @binding(5) var<uniform> exposureMetering:ExposureMetering;
@group(0) @binding(6) var<storage,read_write> measuredExposure:vec4f;
var<workgroup> localExposureBins:array<atomic<u32>,64>;

@compute @workgroup_size(8,8)
fn meterExposure(@builtin(global_invocation_id) id:vec3u,@builtin(local_invocation_index) index:u32) {
    atomicStore(&localExposureBins[index],0u);
    workgroupBarrier();
    let dimensions=textureDimensions(hdr);
    let grid=min(dimensions,vec2u(256u));
    if(all(id.xy<grid)){
        let point=vec2i((vec2f(id.xy)+.5)*vec2f(dimensions)/vec2f(grid));
        let encoded=textureLoad(hdr,point,0).rgb;
        let linear=max((exp2(encoded)-1.)/256.,vec3f(0));
        let bakedGain=exp2(clamp(exposureMetering.compensationMeterAndDelta.x,-8.,8.));
        let weighing=exposureMetering.weighing;
        let luminance=dot(linear,select(vec3f(.2126,.7152,.0722),vec3f(1./3.),weighing.z>.5))/bakedGain;
        let metered=select(luminance,min(luminance,weighing.y),weighing.y>0.);
        let bin=u32(clamp((log2(max(metered,1e-10))+16.)*2.,0.,63.));
        if(luminance>0.&&luminance>=weighing.x){atomicAdd(&localExposureBins[bin],1u);}
    }
    workgroupBarrier();
    let count=atomicLoad(&localExposureBins[index]);
    if(count>0u){atomicAdd(&exposureBins[index],count);}
}

@compute @workgroup_size(1)
fn adaptExposure() {
    var total=0.;
    for(var i=0u;i<64u;i++){total+=f32(atomicLoad(&exposureBins[i]));}
    let low=total*.1;
    let high=total*.9;
    var cumulative=0.;
    var weighted=0.;
    var weight=0.;
    for(var i=0u;i<64u;i++){
        let end=cumulative+f32(atomicLoad(&exposureBins[i]));
        let inside=max(0.,min(end,high)-max(cumulative,low));
        weighted+=inside*(-16.+(f32(i)+.5)*.5);
        weight+=inside;
        cumulative=end;
    }
    if(weight<=0.){return;}
    let settings=exposureMetering.limitsAndSpeeds;
    let targetEv=clamp(weighted/weight+exposureMetering.compensationMeterAndDelta.y,settings.x,settings.y);
    var ev=targetEv;
    if(measuredExposure.z>0.){
        let speed=select(settings.w,settings.z,targetEv>measuredExposure.x);
        ev=mix(measuredExposure.x,targetEv,1.-exp(-speed*exposureMetering.compensationMeterAndDelta.z));
    }
    let compensation=exposureMetering.compensationMeterAndDelta.x;
    let stops=clamp(compensation-clamp(compensation,-8.,8.)-ev,-80.,80.);
    measuredExposure=vec4f(ev,exp2(stops)/1.2,1.,0.);
}
@vertex fn screen(@builtin(vertex_index) i:u32) -> @builtin(position) vec4f {
    let p=vec2f(f32((i<<1u)&2u),f32(i&2u));
    return vec4f(p*2.-1.,0.,1.);
}
@fragment fn display(@builtin(position) point:vec4f) -> @location(0) vec4f {
    var at=vec2i(point.xy);
    // 粗く描くときは、整数倍で写す。割り切れない余りは黒。
    if(environment.pixel.z>0.){
        let local=floor((point.xy-environment.pixel.xy)/environment.pixel.z);
        if(any(local<vec2f(0.))||any(local>=environment.display.zw)){return vec4f(0.,0.,0.,1.);}
        at=vec2i(local);
    }
    let color=toneMapped(at);
    let levels=environment.pixel.w;
    if(levels>1.5){
        return vec4f(floor(saturate(color)*(levels-1.)+.5)/(levels-1.),1.);
    }
    return vec4f(color,1.);
}
fn toneMapped(at:vec2i) -> vec3f {
    let encoded=textureLoad(hdr,at,0);
    let c=((exp2(encoded.rgb)-1.)/256.)*displayExposure.y;
    if(encoded.a<.5 && environment.atmosphere.w>0){
        return linearToSrgb(log2(1+c));
    }
    if(encoded.a>.5 && environment.display.x>0){
        return linearToSrgb(unrealFilmic(c));
    }
    return pow(c/(1.+c),vec3f(1./2.2));
}
@fragment fn sky(@builtin(position) point:vec4f) -> @location(0) vec4f {
    let size=environment.display.zw;
    let ray=(2*point.xy/size-1)*vec2f(size.x/size.y,1)*environment.display.y;
    let radiance=environment.atmosphere.xyz/(1+dot(ray,ray));
    return vec4f(log2(vec3f(1)+256*radiance),0);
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
