struct Camera {
    angles: vec4f, position: vec4f, lightProjection: mat4x4f,
    sun: vec4f, sky: vec4f, atmosphere: vec4f, toward: vec4f,
    // chosen は光を出す物の番号の範囲と、ドラッグで動かす物の番号の範囲。
    chosen: vec4f, cueAxis: vec4f, cueSide: vec4f, cueCenter: vec4f, moved: mat4x4f,
    // outline は中心、線の半分の太さ、探す画素数。flow は流れ、模様の数、画素の倍率、面の光の強さ。
    // shade.z は霧の濃さ（カメラの高さでの値）、shade.w は高さで霧が薄くなる割合。
    outline: vec4f, flow: vec4f, shade: vec4f, arc: array<vec4f,16>, exposure: vec4f,
    // 見え方の種類、平行投影で写す高さ（透視は 0）、描いた細かさ（画面の画素に対する割合）。
    lens: vec4f,
    // 深度の表示で、黒と白にする奥行き（log2(1+m)）。
    depths: vec4f,
}
@group(0) @binding(0) var<uniform> camera: Camera;
@group(0) @binding(1) var encodedScene: texture_2d<f32>;
@group(1) @binding(0) var shadowMap: texture_depth_2d;
@group(1) @binding(1) var shadowSampler: sampler_comparison;
struct Vertex { @builtin(position) position: vec4f, @location(0) color: vec3f, @location(1) distance: f32,
    @location(2) world: vec3f, @location(3) @interpolate(flat) isGround: u32,
    @location(4) @interpolate(flat) grid: vec3f, @location(5) mainColor: vec3f, @location(6) subColor: vec3f,
    @location(7) @interpolate(flat) selected: u32, @location(8) normal: vec3f, @location(9) near: vec3f }
const points = array<vec3f,8>(
    vec3f(-1,-1,-1), vec3f(1,-1,-1), vec3f(1,1,-1), vec3f(-1,1,-1),
    vec3f(-1,-1,1), vec3f(1,-1,1), vec3f(1,1,1), vec3f(-1,1,1));
const faces = array<u32,36>(
    0,3,2,0,2,1, 4,5,6,4,6,7, 0,4,7,0,7,3,
    1,2,6,1,6,5, 0,1,5,0,5,4, 3,7,6,3,6,2);
const colors = array<vec3f,6>(
    vec3f(.08,.55,.42), vec3f(.13,.41,.65), vec3f(.68,.25,.12),
    vec3f(.58,.37,.12), vec3f(.14,.28,.40), vec3f(.23,.78,.58));
const groundTiles = array<vec2f,6>(vec2f(-50,-50),vec2f(50,-50),vec2f(50,50),vec2f(-50,-50),vec2f(50,50),vec2f(-50,50));
@vertex fn vs(@builtin(vertex_index) i:u32) -> Vertex {
    var world: vec3f;
    var color = vec3f(.12,.17,.21);
    if (i<36u) {
        let point=points[faces[i]];
        let c=cos(camera.angles.w); let s=sin(camera.angles.w);
        world=vec3f(point.x*c+point.z*s,point.y+1,point.z*c-point.x*s);
        color=colors[i/6u];
    } else {
        let tile=groundTiles[i-36u]; world=vec3f(tile.x,0,tile.y);
    }
    return project(world,color,u32(i>=36u));
}
struct InstanceData {
    world: mat4x4f,
    colorAndNode: vec4f,
    grid: vec4f,
    mainColor: vec4f,
    subColor: vec4f,
}
@group(0) @binding(10) var<storage, read> instances: array<InstanceData>;
fn transformNormal(pose:mat4x4f,normal:vec3f) -> vec3f {
    let x=pose[0].xyz;
    let y=pose[1].xyz;
    let z=pose[2].xyz;
    let yz=cross(y,z);
    let transformed=normal.x*yz+normal.y*cross(z,x)+normal.z*cross(x,y);
    let magnitude=length(transformed);
    if(magnitude==0.) { return vec3f(0.); }
    return transformed*(select(1.,-1.,dot(x,yz)<0.)/magnitude);
}
@vertex fn scene(@location(0) local:vec3f,@location(1) normal:vec3f,@builtin(instance_index) instanceIndex:u32) -> Vertex {
    let inst=instances[instanceIndex];
    let node=inst.colorAndNode.w;
    let world=(inst.world*vec4f(local,1)).xyz;
    var result=project(place(world,node),inst.colorAndNode.rgb,0u);
    result.grid=inst.grid.xyz;
    result.mainColor=inst.mainColor.rgb;
    result.subColor=inst.subColor.rgb;
    result.selected=u32(node>=camera.chosen.x-.25 && node<=camera.chosen.y+.25);
    result.normal=transformNormal(inst.world,normal);
    if(dragged(node)){
        // 面の向きは、拡縮で傾きが変わる分を補って回す。
        let m=mat3x3f(camera.moved[0].xyz,camera.moved[1].xyz,camera.moved[2].xyz);
        result.normal=mat3x3f(cross(m[1],m[2]),cross(m[2],m[0]),cross(m[0],m[1]))*result.normal*sign(determinant(m));
    }
    return result;
}
fn dragged(node:f32) -> bool { return node>=camera.chosen.z-.25 && node<=camera.chosen.w+.25; }
fn place(world:vec3f,node:f32) -> vec3f {
    if(dragged(node)){return (camera.moved*vec4f(world,1)).xyz;}
    return world;
}
fn project(world:vec3f,color:vec3f,isGround:u32) -> Vertex {
    let p=world-camera.position.xyz;
    let c=cos(camera.angles.x); let s=sin(camera.angles.x);
    let x=p.x*c-p.z*s;
    let z=p.z*c+p.x*s;
    let tilt=cos(camera.angles.y); let tip=sin(camera.angles.y);
    let y=p.y*tilt+z*tip;
    let distance=z*tilt-p.y*tip;
    let fov=select(2.0,camera.position.w,camera.position.w>0.0);
    var position=vec4f(fov*x/camera.angles.z,fov*y,distance-.08,distance);
    // 平行投影は、奥行きで割らない。奥行きは断片側で対数にして書くので、ここでは写す範囲だけを決める。
    if(camera.lens.y>0){position=vec4f(2*x/(camera.lens.y*camera.angles.z),2*y/camera.lens.y,(distance-.08)/10000,1);}
    return Vertex(position,color,distance,world,isGround,
        vec3f(0),vec3f(0),vec3f(0),0u,vec3f(0),p);
}
fn gridLine(distance:vec2f,width:vec2f,halfLine:f32) -> f32 {
    let footprint=max(width,vec2f(.000001));
    let center=fract(distance+.5)-.5;
    let lower=max(center-.5*footprint,vec2f(-halfLine));
    let upper=min(center+.5*footprint,vec2f(halfLine));
    let covered=clamp((upper-lower)/footprint,vec2f(0),vec2f(1));
    let line=mix(covered,vec2f(2*halfLine),smoothstep(vec2f(.5),vec2f(1),footprint));
    return line.x+line.y-line.x*line.y;
}
struct Pixel { @location(0) color: vec4f, @builtin(frag_depth) depth: f32 }
@fragment fn fs(v:Vertex) -> Pixel {
    let ground=v.world.xz;
    let cell=abs(fract(ground-.5)-.5)/max(fwidth(ground),vec2f(.001));
    let line=(1-min(min(cell.x,cell.y),1))*exp(-.045*v.distance);
    return encodePixel(v.color+select(vec3f(0),vec3f(.10,.15,.18)*line,v.isGround!=0u),v.distance);
}
@fragment fn scene_fs(v:Vertex) -> Pixel {
    let normal=abs(cross(dpdx(v.world),dpdy(v.world)));
    let scale=1/max(v.grid.x,.001);
    let divisions=max(v.grid.y,1);
    let uv=v.world*scale;
    let width=fwidth(uv);
    let alongX=normal.x>=normal.y && normal.x>=normal.z;
    let alongY=normal.y>normal.x && normal.y>=normal.z;
    let plane=select(select(uv.xy,uv.yz,alongX),uv.xz,alongY);
    let planeWidth=select(select(width.xy,width.yz,alongX),width.xz,alongY);
    let sub=gridLine(plane*divisions,planeWidth*divisions,v.grid.z);
    let main=gridLine(plane,planeWidth,v.grid.z);
    let gridColor=mix(mix(v.color,v.subColor,sub),v.mainColor,main);
    let albedo=select(v.color,gridColor,v.grid.x>0);
    let projected=(camera.lightProjection*vec4f(v.world,1)).xyz;
    // 比較サンプラーが参照するシャドウマップ1テクセル分の深度差を受光面から求める。
    let dx=dpdx(projected);
    let dy=dpdy(projected);
    let determinant=dx.x*dy.y-dx.y*dy.x;
    let gradientOverDet=vec2f(dx.z*dy.y-dx.y*dy.z,dx.x*dy.z-dx.z*dy.x);
    let texelSize=2/vec2f(textureDimensions(shadowMap));
    let texelDepthSpan=dot(abs(gradientOverDet),texelSize)/max(abs(determinant),1e-12);
    var visibility=1.0;
    if (camera.sky.w>0 && all(abs(projected.xy)<vec2f(1)) && projected.z>=0 && projected.z<=1) {
        let shadowUv=projected.xy*vec2f(.5,-.5)+.5;
        let bias=max(camera.sun.w,texelDepthSpan);
        visibility=textureSampleCompareLevel(shadowMap,shadowSampler,shadowUv,shadowDepth(projected.z-bias));
    }
    let facing=v.normal/max(length(v.normal),1e-6);
    let direct=max(0,dot(facing,camera.toward.xyz));
    let mode=camera.lens.x;
    var surface=albedo;
    if(mode>2.5 && mode<3.5){surface=vec3f(.5);}
    var color=surface*(camera.sky.xyz+camera.sun.xyz*direct*visibility);
    if(camera.shade.z>0){color=mix(fogColor(),color,fogLeft(v.near));}
    // 光を当てない種類は、見せたい画面の色を線形の光に戻して書く。
    if(mode>.5 && mode<1.5){color=albedo;}
    if(mode>3.5 && mode<4.5){color=srgbToLinear(facing*.5+.5);}
    if(mode>4.5){color=srgbToLinear(vec3f(clamp((log2(1+max(0,v.distance))-camera.depths.x)/(camera.depths.y-camera.depths.x),0,1)));}
    var pixel=encodePixel(color,v.distance);
    // 選択の光は露出の計測に混ぜない。強さだけを A に書き、露出を合わせた後の線形の光に足す。
    if(v.selected!=0u){pixel.color.a=2+passing(v.near);}
    return pixel;
}
// 遠くの空と同じ色にする。空のないシーンでは、物に当たる空の光を使う。
fn fogColor() -> vec3f { return select(camera.sky.xyz,camera.atmosphere.xyz*.8,any(camera.atmosphere.xyz>vec3f(0))); }
// カメラから見た位置までの間に、霧を抜けて届く光の割合。濃さは高さ 1 m ごとに 2^(-割合) 倍になる。
fn fogLeft(away:vec3f) -> f32 {
    let rise=camera.shade.w*away.y*.6931472;
    var mean=1.;
    if(abs(rise)>.001){mean=(1-exp(-clamp(rise,-20.,20.)))/rise;}
    return exp(-camera.shade.z*length(away)*max(mean,0));
}
@fragment fn wire_fs(v:Vertex) -> Pixel {
    var pixel=encodePixel(srgbToLinear(mix(linearToSrgb(clamp(v.color,vec3f(0),vec3f(1))),vec3f(1),.35)),v.distance);
    if(v.selected!=0u){pixel.color.a=2+passing(v.near);}
    return pixel;
}
fn logDepth(distance:f32) -> f32 { return min(1,log2(1+max(0,distance))/log2(10001.0)); }
fn encodePixel(color:vec3f,distance:f32) -> Pixel {
    return Pixel(vec4f(log2(vec3f(1)+color),1),logDepth(distance));
}
struct SkyVertex { @builtin(position) position:vec4f, @location(0) screen:vec2f }
@vertex fn sky_vs(@builtin(vertex_index) i:u32) -> SkyVertex {
    let screen=vec2f(f32((i<<1u)&2u),f32(i&2u))*2-1;
    return SkyVertex(vec4f(screen,1,1),screen);
}
@fragment fn sky_fs(v:SkyVertex) -> @location(0) vec4f {
    var ray=v.screen*vec2f(camera.angles.z,1)/camera.position.w;
    if(camera.lens.y>0){ray=vec2f(0);}
    let falloff=1/(1+dot(ray,ray));
    return vec4f(log2(vec3f(1)+camera.atmosphere.xyz*falloff),0);
}
@fragment fn display_fs(@builtin(position) position:vec4f) -> @location(0) vec4f {
    if(camera.lens.z>.999 && camera.lens.z<1.001){return vec4f(shownAt(vec2i(position.xy),position.xy),1);}
    // 細かさを変えて描いたときは、画面の色にしてから、隣の 4 画素をなめらかにつなぐ。
    let place=position.xy*camera.lens.z-.5;
    let low=floor(place);
    let part=place-low;
    let last=vec2i(textureDimensions(encodedScene))-1;
    let a=clamp(vec2i(low),vec2i(0),last);
    let b=clamp(vec2i(low)+1,vec2i(0),last);
    return vec4f(mix(mix(shownAt(a,vec2f(a)+.5),shownAt(vec2i(b.x,a.y),vec2f(f32(b.x),f32(a.y))+.5),part.x),
        mix(shownAt(vec2i(a.x,b.y),vec2f(f32(a.x),f32(b.y))+.5),shownAt(b,vec2f(b)+.5),part.x),part.y),1);
}
fn shownAt(at:vec2i,position:vec2f) -> vec3f { return overlay(displayed(textureLoad(encodedScene,at,0),position),at); }
// 線形の光を画面の色にする。明るさがそろうように、ゲーム用の scene.wgsl の display と同じ式を使う。
fn displayed(encoded:vec4f,position:vec2f) -> vec3f {
    // シーンを開いていないときの見本の箱は、画面の色で描いてある。
    if(camera.atmosphere.w<.5){return encoded.rgb;}
    // ゲームの描画結果は、画面の色になっている。選んだ物の光だけを、線形の光に戻して足す。
    if(camera.atmosphere.w>2.5){
        let shown=pictured(position);
        if(encoded.a<1.5){return shown;}
        return clamp(linearToSrgb(mix(srgbToLinear(shown),vec3f(.36,.13,1.0),.34)+(encoded.a-2)*vec3f(.62,.56,.42)),vec3f(0),vec3f(1));
    }
    // 中間色の A は、0 が背景、1 が物、2 以上が選んだ物で、2 を超えた分が選択の光の強さ。
    var c=exposed(encoded.rgb);
    let mode=camera.lens.x;
    if(encoded.a>.5 && mode>.5 && (mode<2.5 || mode>3.5)){
        // 光を当てない種類は、露出とフィルム調を通さない。
        c=exp2(encoded.rgb)-1;
        if(encoded.a>1.5){c=mix(c,vec3f(.36,.13,1.0),.34)+(encoded.a-2)*vec3f(.62,.56,.42);}
        return clamp(linearToSrgb(c),vec3f(0),vec3f(1));
    }
    if(encoded.a>1.5){c=mix(c,vec3f(.36,.13,1.0),.34)+(encoded.a-2)*vec3f(.62,.56,.42);}
    if(encoded.a<.5 && camera.toward.w>.5){return linearToSrgb(log2(1+c));}
    if(encoded.a>.5 && camera.atmosphere.w>1.5){return linearToSrgb(unrealFilmic(c));}
    return pow(c/(1+c),vec3f(1/2.2));
}
fn linearToSrgb(linear:vec3f) -> vec3f {
    return select(1.055*pow(linear,vec3f(1/2.4))-.055,12.92*linear,linear<=vec3f(.0031308));
}
// ゲーム用シェーダーと同じ AP1 のカーブを使い、出力先の色空間へ戻す。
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
fn shadowDepth(depth:f32) -> f32 { return log2(1+clamp(depth,0,1)); }
@vertex fn shadow_vs(@location(0) local:vec3f,@builtin(instance_index) instanceIndex:u32) -> @builtin(position) vec4f {
    let inst=instances[instanceIndex];
    let world=(inst.world*vec4f(local,1)).xyz;
    return camera.lightProjection*vec4f(place(world,inst.colorAndNode.w),1);
}
@fragment fn shadow_fs(@builtin(position) position:vec4f) -> @builtin(frag_depth) f32 {
    return shadowDepth(position.z);
}
