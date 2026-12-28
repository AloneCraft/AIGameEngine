import {writeZip} from "./studio-archive.js";

const textLimit=4*1024*1024;
const assetLimit=64*1024*1024;
const encoder=new TextEncoder();
const textPath=/\.(cs|json)$/iu;
const assetPath=/\.glb$/iu;
const anyFile=/.+/u;
const portableSegment=/^[^<>:"/\\|?*\x00-\x1f\x7f]+$/u;
const reservedName=/^(con|prn|aux|nul|com[1-9¹²³]|lpt[1-9¹²³])(?:\.|$)/iu;
const skippedFolders=new Set([".git",".vs",".cge","bin","obj"]);
const workspaceLock="aigameengine-studio-workspace";

function pathSegments(path,extension=textPath) {
    const segments=path.split("/");
    if(path.length>512 || segments.length>24 || segments.some(s=>!s || s==="." || s===".." || /[\\:\x00-\x1f]/u.test(s))
        || !extension.test(segments.at(-1))) {
        throw new Error("ブラウザーの作業フォルダー内にある対応ファイルのパスを指定してください。");
    }
    return segments;
}

async function workspace() {
    if(!navigator.storage?.getDirectory){
        throw new Error("このページではブラウザーの作業ストレージを開けません。");
    }
    const root=await navigator.storage.getDirectory();
    return root.getDirectoryHandle("aigameengine-studio",{create:true});
}

/** 作業フォルダーの中の 1 つのプロジェクト。名前がなければ、作業フォルダーそのもの。 */
export async function projectFolder(project) {
    const root=await workspace();
    if(!project) return root;
    return root.getDirectoryHandle(pathSegments(project,anyFile)[0]);
}

/** 編集できる種類でなくても、文字として読む。先頭の印（BOM）は、C# の読み方に合わせて外れる。 */
export async function readProjectFile(project,path) {
    const {directory,name}=await locate(project+"/"+path,false,anyFile);
    return new TextDecoder("utf-8",{fatal:true}).decode(await (await (await directory.getFileHandle(name)).getFile()).arrayBuffer());
}

async function locate(path,create,extension) {
    const segments=pathSegments(path,extension);
    const name=segments.pop();
    let directory=await workspace();
    for(const segment of segments) directory=await directory.getDirectoryHandle(segment,{create});
    return {directory,name};
}

async function revision(bytes) {
    const hash=await crypto.subtle.digest("SHA-256",bytes);
    return Array.from(new Uint8Array(hash),n=>n.toString(16).padStart(2,"0")).join("");
}

async function readFile(handle) {
    const file=await handle.getFile();
    if(file.size>textLimit) throw new Error("このファイルはテキスト編集の上限である 4 MiB を超えています。");
    const bytes=await file.arrayBuffer();
    return {text:new TextDecoder("utf-8",{fatal:true}).decode(bytes),revision:await revision(bytes)};
}

const confirmLeaving=event=>event.preventDefault();
export function askBeforeLeaving(ask) {
    // 要らない間は外す。付けたままだと、ブラウザーがページを記憶に残せなくなる。
    if(ask) window.addEventListener("beforeunload",confirmLeaving);
    else window.removeEventListener("beforeunload",confirmLeaving);
}

export async function listFiles() {
    const result=[];
    async function visit(directory,prefix) {
        for await(const [name,handle] of directory.entries()) {
            const path=prefix+name;
            if(handle.kind==="directory"){
                // 束と実行の結果は、道具が作る物なので、一覧に出さない。
                if(name.toLowerCase()!==".cge") await visit(handle,path+"/");
            }
            else if(/\.(cs|json)$/iu.test(name)) result.push(path);
        }
    }
    await visit(await workspace(),"");
    return JSON.stringify(result.sort());
}

export async function readText(path) {
    const {directory,name}=await locate(path,false);
    return JSON.stringify(await readFile(await directory.getFileHandle(name)));
}

export async function saveText(path,text,expectedRevision) {
    const bytes=encoder.encode(text);
    if(bytes.length>textLimit) throw new Error("このファイルはテキスト編集の上限である 4 MiB を超えています。");
    pathSegments(path);
    if(!navigator.locks) throw new Error("このブラウザーではタブ間の保存を調整できません。");
    return navigator.locks.request(workspaceLock,{mode:"shared"},()=>navigator.locks.request("aigameengine-studio:"+path,async()=>{
        const {directory,name}=await locate(path,!expectedRevision);
        let handle;
        try { handle=await directory.getFileHandle(name); }
        catch(error) { if(error.name!=="NotFoundError") throw error; }
        if(handle ? !expectedRevision || (await readFile(handle)).revision!==expectedRevision : expectedRevision) {
            throw new Error("保存先が変更されています。編集内容を退避してから、対象ファイルを開き直してください。");
        }
        const exists=Boolean(handle);
        const nextRevision=await revision(bytes);
        let stream;
        try {
            handle??=await directory.getFileHandle(name,{create:true});
            stream=await handle.createWritable();
            await stream.write(bytes);
            await stream.close();
        } catch(error) {
            await stream?.abort().catch(()=>{});
            if(!exists&&handle) await directory.removeEntry(name).catch(()=>{});
            throw error;
        }
        return nextRevision;
    }));
}

export async function pickTextFile() {
    const [file]=await pickFiles(false);
    if(!file) return null;
    if(file.size>textLimit) throw new Error("取り込めるテキストファイルは 4 MiB までです。");
    const text=new TextDecoder("utf-8",{fatal:true}).decode(await file.arrayBuffer());
    return JSON.stringify({name:file.name,text});
}

async function pickFiles(folder) {
    const picker=document.createElement("input");
    picker.type="file";
    if(folder) picker.webkitdirectory=true;
    else picker.accept=".cs,.json";
    picker.hidden=true;
    document.body.append(picker);
    try {
        return await new Promise(resolve=>{
            picker.addEventListener("change",()=>resolve(Array.from(picker.files)),{once:true});
            picker.addEventListener("cancel",()=>resolve([]),{once:true});
            picker.click();
        });
    } finally { picker.remove(); }
}

export async function importFolder() {
    if(!navigator.locks) throw new Error("このブラウザーではタブ間の保存を調整できません。");
    const files=await pickFiles(true);
    if(!files.length) return null;
    const entries=[];
    for(const file of files){
        const path=file.webkitRelativePath;
        if(skipArchivePath(path))continue;
        portablePath(path);
        if(textPath.test(path)&&!isKit(path)&&file.size>textLimit){
            throw new Error(path+" は取り込みサイズの上限を超えています。");
        }
        entries.push({file,path});
    }
    // 目次は最後に写す。途中で止まったときに、新しい目次と古い中身が組にならない。
    entries.sort((a,b)=>Number(/\/kit\.json$/iu.test(a.path)&&isKit(a.path))-Number(/\/kit\.json$/iu.test(b.path)&&isKit(b.path)));
    return navigator.locks.request(workspaceLock,{mode:"shared"},()=>copyFolder(entries,files.length));
}

async function copyFolder(entries,selectedCount){
    let added=0, existing=0;
    // 束は道具が作る物なので、新しい物に置き換える。編集したファイルは残る。
    for(const {path} of entries){
        if(!isKit(path)) continue;
        try{
            const {directory}=await locate(path,false,anyFile);
            await directory.removeEntry("kit.json");
        }catch(error){if(error.name!=="NotFoundError")throw error;}
        break;
    }
    for(const {file,path} of entries){
        try {
            const copied=await navigator.locks.request("aigameengine-studio:"+path,async()=>{
                const {directory,name}=await locate(path,true,anyFile);
                try { await directory.getFileHandle(name);if(!isKit(path)) return false; }
                catch(error) { if(error.name!=="NotFoundError")throw error; }
                const target=await directory.getFileHandle(name,{create:true});
                try { await file.stream().pipeTo(await target.createWritable()); }
                catch(error) { await directory.removeEntry(name).catch(()=>{});throw error; }
                return true;
            });
            if(copied) added++;else existing++;
        } catch(error) {
            throw new Error(added+" 件を取り込んだあと "+path+" で停止しました。"+error.message);
        }
    }
    return JSON.stringify({added,existing,skipped:selectedCount-entries.length});
}

/** ブラウザーで動かすための束。ほかの .cge の中身と違い、取り込みと書き出しに含める。 */
const isKit=path=>/^[^/]+\/\.cge\/browser-kit\/kit\.(json|bin)$/iu.test(path);

function skipArchivePath(path){
    const segments=path.split("/");
    if(isKit(path)) return false;
    return segments.slice(1,-1).some(name=>skippedFolders.has(name.toLowerCase()))
        ||[".aige.local.props",".authoring.lock"].includes(segments.at(-1).toLowerCase());
}

function portablePath(path){
    const segments=pathSegments(path,anyFile);
    if(segments.some(name=>!portableSegment.test(name)||reservedName.test(name)||/[. ]$/u.test(name))){
        throw new Error(path+" は移動先の OS でも使えるファイル名に変更してください。");
    }
    return segments;
}

export async function exportProject(project,notify){
    if(!navigator.locks || typeof showSaveFilePicker!=="function"){
        throw new Error("このブラウザーでは ZIP を直接保存できません。ファイル保存に対応したブラウザーで開いてください。");
    }
    if(portablePath(project).length!==1)throw new Error("書き出すプロジェクトを開いてください。");
    let target;
    try{
        target=await showSaveFilePicker({suggestedName:project+".zip",types:[{description:"ZIP",accept:{"application/zip":[".zip"]}}]});
    }catch(error){
        if(error.name==="AbortError")return false;
        throw error;
    }
    return navigator.locks.request(workspaceLock,async()=>{
        const entries=[];
        const paths=new Set();
        async function visit(directory,prefix){
            for await(const [name,handle] of directory.entries()){
                const path=prefix+"/"+name;
                if(handle.kind==="directory"){
                    const kit=/^[^/]+\/\.cge(\/browser-kit)?$/iu.test(path);
                    if(kit||!skippedFolders.has(name.toLowerCase()))await visit(handle,path);
                }else if(!skipArchivePath(path)){
                    portablePath(path);
                    const key=path.normalize("NFC").toUpperCase();
                    if(paths.has(key))throw new Error(path+" は ZIP 内でほかのファイルと同じ名前になります。");
                    paths.add(key);
                    entries.push({path,file:await handle.getFile()});
                }
            }
        }
        await visit(await (await workspace()).getDirectoryHandle(project),project);
        if(entries.length===0)throw new Error("書き出すファイルがありません。");
        entries.sort((a,b)=>a.path<b.path?-1:a.path>b.path?1:0);
        let percent=-1;
        await writeZip(entries,await target.createWritable(),(written,total)=>{
            const next=Math.floor(written/total*100);
            if(next!==percent){percent=next;notify(percent);}
        });
        return true;
    });
}

export async function readGlb(path) {
    try{
        const {directory,name}=await locate(path,false,assetPath);
        const file=await (await directory.getFileHandle(name)).getFile();
        if(file.size>assetLimit)throw new Error("GLB のプレビュー上限は 64 MiB です。");
        return {bytes:new Uint8Array(await file.arrayBuffer())};
    }catch(error){
        if(error.name==="NotFoundError")return null;
        throw error;
    }
}

export const glbBytes=asset=>asset.bytes;
