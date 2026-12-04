import {readZipEntries,writeZip} from "./studio-archive.js";

const textLimit=4*1024*1024;
const assetLimit=64*1024*1024;
const thumbnailLimit=16*1024*1024;
const encoder=new TextEncoder();
const textPath=/\.(cs|json|md)$/iu;
const assetPath=/\.glb$/iu;
const imagePath=/\.(png|jpe?g|webp)$/iu;
const audioPath=/\.wav$/iu;
const previewPath=/\.(glb|png|jpe?g|webp|wav)$/iu;
const anyFile=/.+/u;
const portableSegment=/^[^<>:"/\\|?*\x00-\x1f\x7f]+$/u;
const reservedName=/^(con|prn|aux|nul|com[1-9¹²³]|lpt[1-9¹²³])(?:\.|$)/iu;
const skippedFolders=new Set([".git",".vs",".cge","bin","obj"]);
const workspaceLock="aigameengine-studio-workspace";
let zipImport;
let previewAudioContext,previewAudioSource,previewAudioVersion=0;

async function coordinatePreference(mode,operation){
    const db=await new Promise((resolve,reject)=>{
        const request=indexedDB.open("aigameengine-studio-preferences",1);
        request.onupgradeneeded=()=>request.result.createObjectStore("settings");
        request.onerror=()=>reject(request.error);
        request.onsuccess=()=>resolve(request.result);
    });
    try{
        return await new Promise((resolve,reject)=>{
            const transaction=db.transaction("settings",mode);
            const request=operation(transaction.objectStore("settings"));
            transaction.oncomplete=()=>resolve(request.result);
            transaction.onabort=()=>reject(transaction.error??request.error);
        });
    }finally{db.close();}
}

export async function readCoordinateDigits(){
    const value=await coordinatePreference("readonly",store=>store.get("coordinateDigits"));
    return Number.isInteger(value)?value:-1;
}

export async function writeCoordinateDigits(value){
    await coordinatePreference("readwrite",store=>store.put(value,"coordinateDigits"));
}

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

async function readEditableBytes(handle) {
    const file=await handle.getFile();
    if(file.size>textLimit) throw new Error("このファイルはテキスト編集の上限である 4 MiB を超えています。");
    return file.arrayBuffer();
}

async function readFile(handle) {
    const bytes=await readEditableBytes(handle);
    return {text:new TextDecoder("utf-8",{fatal:true}).decode(bytes),revision:await revision(bytes)};
}

async function writeFileBytes(handle,bytes) {
    const stream=await handle.createWritable();
    try {
        await stream.write(bytes);
        await stream.close();
    } catch(error) {
        await stream.abort().catch(()=>{});
        throw error;
    }
}

export async function listFiles() {
    return navigator.locks?navigator.locks.request(workspaceLock,{mode:"shared"},collectFiles):collectFiles();
}

async function collectFiles() {
    const text=[],assets=[];
    async function visit(directory,prefix) {
        for await(const [name,handle] of directory.entries()) {
            const path=prefix+name;
            if(handle.kind==="directory") await visit(handle,path+"/");
            else if(textPath.test(name)) text.push(path);
            else if(previewPath.test(name)) assets.push(path);
        }
    }
    await visit(await workspace(),"");
    return JSON.stringify([...text.sort(),...assets.sort()]);
}

export async function listCollisionModels(projectPrefix) {
    const assets=[];
    const segments=pathSegments(projectPrefix+"Assets",anyFile);
    let directory=await workspace();
    try {
        for(const segment of segments) directory=await directory.getDirectoryHandle(segment);
    } catch(error) {
        if(error.name==="NotFoundError") return "[]";
        throw error;
    }
    async function visit(folder,prefix) {
        for await(const [name,handle] of folder.entries()) {
            const path=prefix+name;
            if(handle.kind==="directory") await visit(handle,path+"/");
            else if(/\.(glb|gltf)$/iu.test(name)) assets.push(path);
        }
    }
    await visit(directory,"Assets/");
    return JSON.stringify(assets);
}

export async function readText(path) {
    const read=async()=>{
        const {directory,name}=await locate(path,false);
        return JSON.stringify(await readFile(await directory.getFileHandle(name)));
    };
    return navigator.locks?navigator.locks.request(workspaceLock,{mode:"shared"},read):read();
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
        try {
            handle??=await directory.getFileHandle(name,{create:true});
            await writeFileBytes(handle,bytes);
        } catch(error) {
            if(!exists&&handle) await directory.removeEntry(name).catch(()=>{});
            throw error;
        }
        return nextRevision;
    }));
}

export async function saveChanges(changesJson) {
    const changes=JSON.parse(changesJson);
    if(!Array.isArray(changes)) throw new Error("保存する変更の一覧を指定してください。");
    if(changes.length===0) return "[]";
    if(!navigator.locks) throw new Error("このブラウザーではタブ間の保存を調整できません。");
    const paths=new Set();
    for(const change of changes){
        if(typeof change?.path!=="string"||typeof change.text!=="string"
            ||typeof change.expectedRevision!=="string"||!change.expectedRevision){
            throw new Error("保存するファイルのパス、内容、リビジョンを指定してください。");
        }
        pathSegments(change.path);
        if(paths.has(change.path)) throw new Error("同じ保存先が複数回指定されています。 "+change.path);
        paths.add(change.path);
    }

    return navigator.locks.request(workspaceLock,async()=>{
        const staged=[];
        for(const {path,text,expectedRevision} of changes){
            let handle;
            try {
                const {directory,name}=await locate(path,false);
                handle=await directory.getFileHandle(name);
            } catch(error) {
                if(error.name!=="NotFoundError") throw error;
                throw new Error("保存先が見つかりません。対象ファイルを開き直してください。 "+path,{cause:error});
            }
            const original=await readEditableBytes(handle);
            if(await revision(original)!==expectedRevision){
                throw new Error("保存先が変更されています。編集内容を退避してから、対象ファイルを開き直してください。 "+path);
            }
            const bytes=encoder.encode(text);
            if(bytes.length>textLimit) throw new Error("このファイルはテキスト編集の上限である 4 MiB を超えています。 "+path);
            staged.push({path,handle,original,expectedRevision,bytes,nextRevision:await revision(bytes)});
        }

        try {
            // close するまでは既存ファイルに反映されないので、先に全ストリームに書き込む。
            for(const change of staged){
                change.stream=await change.handle.createWritable();
                await change.stream.write(change.bytes);
            }
            for(const change of staged){
                change.closeAttempted=true;
                await change.stream.close();
                change.closed=true;
            }
        } catch(error) {
            for(const change of staged){
                if(change.stream&&!change.closed) await change.stream.abort().catch(()=>{});
            }
            const failed=[];
            for(let index=staged.length-1;index>=0;index--){
                const change=staged[index];
                if(!change.closeAttempted) continue;
                try {
                    const current=await readEditableBytes(change.handle).then(revision).catch(()=>null);
                    if(current===change.expectedRevision) continue;
                    await writeFileBytes(change.handle,change.original);
                } catch(rollbackError) {
                    failed.push({path:change.path,error:rollbackError});
                }
            }
            if(failed.length){
                throw new Error("複数ファイルの保存に失敗し、元に戻せなかったファイルがあります。 "+failed.map(change=>change.path).join("、"),
                    {cause:new AggregateError([error,...failed.map(change=>change.error)])});
            }
            throw error;
        }
        return JSON.stringify(staged.map(change=>change.nextRevision));
    });
}

export async function pickTextFile() {
    const [file]=await pickFiles(false);
    if(!file) return null;
    if(file.size>textLimit) throw new Error("取り込めるテキストファイルは 4 MiB までです。");
    const text=new TextDecoder("utf-8",{fatal:true}).decode(await file.arrayBuffer());
    return JSON.stringify({name:file.name,text});
}

async function pickFiles(folder,accept=".cs,.json,.md") {
    const picker=document.createElement("input");
    picker.type="file";
    if(folder) picker.webkitdirectory=true;
    else picker.accept=accept;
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

export async function importPreviewFile(target,project) {
    if(!navigator.locks)throw new Error("このブラウザーではタブ間の保存を調整できません。");
    const [file]=await pickFiles(false,".glb,.png,.jpg,.jpeg,.webp,.wav");
    if(!file)return null;
    if(!previewPath.test(file.name)||file.size>assetLimit)throw new Error("GLB、対応画像、WAV を 64 MiB 以下で選んでください。");
    const isAudio=audioPath.test(file.name);
    const path=target||(isAudio&&project?`${project}/Assets/Sounds/${file.name}`:file.name);
    const segments=portablePath(path);
    if(path.slice(path.lastIndexOf('.')).toLowerCase()!==file.name.slice(file.name.lastIndexOf('.')).toLowerCase()){
        throw new Error("保存先の拡張子は元の素材と同じにしてください。");
    }
    if(isAudio){
        if(segments.length<3||segments[1]!=="Assets"){
            throw new Error("WAV の保存先はゲームの Assets フォルダーです。ゲームのシーンかコードを開くか、保存先を指定してください。");
        }
        const header=new Uint8Array(await file.slice(0,12).arrayBuffer());
        if(header.length!==12||String.fromCharCode(...header.slice(0,4))!=="RIFF"||String.fromCharCode(...header.slice(8))!=="WAVE"){
            throw new Error("RIFF/WAVE 形式の WAV を選んでください。");
        }
    }
    const result=JSON.parse(await navigator.locks.request(workspaceLock,{mode:"shared"},()=>copyFolder([{file,path}],1)));
    if(result.existing)throw new Error("同じパスに素材があります。別の保存先を指定してください。");
    return path;
}

export function stopAudioPreview(){
    previewAudioVersion++;
    if(previewAudioSource){
        previewAudioSource.stop();
        previewAudioSource.disconnect();
        previewAudioSource=undefined;
    }
}

export async function playAudioPreview(path){
    stopAudioPreview();
    const version=previewAudioVersion;
    const context=previewAudioContext??=new AudioContext();
    // OPFS 読み込みより先に、クリックから再生を解禁する。
    await context.resume();
    const asset=await readBinary(path,audioPath,assetLimit);
    if(!asset)throw new Error("WAV が見つかりません。");
    const buffer=await context.decodeAudioData(asset.bytes.buffer);
    if(version!==previewAudioVersion)return false;
    const source=context.createBufferSource();
    source.buffer=buffer;
    source.connect(context.destination);
    source.onended=()=>{
        if(source===previewAudioSource){previewAudioSource=undefined;source.disconnect();}
    };
    source.start();
    previewAudioSource=source;
    return true;
}

export async function copyAudioReference(path){
    const segments=portablePath(path);
    if(segments.length<3||segments[1]!=="Assets"||!audioPath.test(path))throw new Error("ゲームの Assets フォルダーにある WAV を選んでください。");
    if(!navigator.clipboard?.writeText)throw new Error("このブラウザーではクリップボードにコピーできません。");
    await navigator.clipboard.writeText(`new global::AIGameEngine.Engine.Core.Authoring.SoundAsset(${JSON.stringify(segments.slice(1).join("/"))})`);
}

export async function saveModelCopy(path,bytes) {
    if(!navigator.locks)throw new Error("このブラウザーではタブ間の保存を調整できません。");
    if(bytes.length>assetLimit)throw new Error("配置用の GLB は 64 MiB までです。");
    const hash=/\/Assets\/Imported\/([0-9a-f]{64})\.glb$/u.exec("/"+path)?.[1];
    if(!hash)throw new Error("配置用 GLB の保存先が不正です。");
    portablePath(path);
    await navigator.locks.request(workspaceLock,{mode:"shared"},()=>navigator.locks.request("aigameengine-studio:"+path,async()=>{
        const {directory,name}=await locate(path,true,assetPath);
        let existing;
        try{existing=await directory.getFileHandle(name);}
        catch(error){if(error.name!=="NotFoundError")throw error;}
        if(existing){
            const file=await existing.getFile();
            if(file.size!==bytes.length||await revision(await file.arrayBuffer())!==hash){
                throw new Error("配置先に異なる素材があります。"+path);
            }
            return;
        }
        const target=await directory.getFileHandle(name,{create:true});
        let stream;
        try{
            stream=await target.createWritable();
            await stream.write(bytes);
            await stream.close();
        }catch(error){
            await stream?.abort().catch(()=>{});
            await directory.removeEntry(name).catch(()=>{});
            throw error;
        }
    }));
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
        if(textPath.test(path)&&file.size>textLimit){
            throw new Error(path+" は取り込みサイズの上限を超えています。");
        }
        entries.push({file,path});
    }
    return navigator.locks.request(workspaceLock,{mode:"shared"},()=>copyFolder(entries,files.length));
}

export async function importZip(notify) {
    const [zip]=await pickFiles(false,".zip,application/zip");
    if(!zip)return null;
    const operation=new AbortController();
    zipImport=operation;
    try{return await importZipFile(zip,notify,operation.signal);}
    catch(error){
        if(error===operation.signal.reason)return JSON.stringify({cancelled:true});
        throw error;
    }finally{zipImport=undefined;}
}

export function cancelZipImport(){zipImport?.abort();}

export async function importZipFile(zip,notify,signal) {
    if(!navigator.locks)throw new Error("このブラウザーではタブ間の保存を調整できません。");
    const archive=await readZipEntries(zip);
    signal?.throwIfAborted();
    const paths=new Map(),files=[];
    let project,total=0,projectCount=0,hasGameSettings=false;
    for(const entry of archive){
        const directory=entry.name.endsWith("/");
        const path=directory?entry.name.slice(0,-1):entry.name;
        const parts=portablePath(path);
        project??=parts[0];
        if(project!==parts[0]||(!directory&&parts.length<2)){
            throw new Error("ZIP の先頭にプロジェクトフォルダーを一つ配置してください。");
        }
        let prefix="";
        for(let index=0;index<parts.length;index++){
            prefix+=(prefix?"/":"")+parts[index];
            const folder=directory||index<parts.length-1;
            const key=prefix.normalize("NFC").toUpperCase();
            const previous=paths.get(key);
            if(previous&&(!folder||!previous.folder||previous.prefix!==prefix)){
                throw new Error("ZIP 内のファイルとフォルダーの名前が重複しています。");
            }
            paths.set(key,{prefix,folder});
        }
        if(directory||skipArchivePath(path))continue;
        if(textPath.test(path)&&entry.size>textLimit)throw new Error(path+" は取り込みサイズの上限を超えています。");
        if(parts.length===2){
            if(/\.csproj$/iu.test(parts[1]))projectCount++;
            if(parts[1]==="game.json")hasGameSettings=true;
        }
        files.push(entry);
        total+=entry.size;
    }
    if(projectCount!==1||!hasGameSettings)throw new Error("ZIP には .csproj 一つと game.json が必要です。");

    return navigator.locks.request(workspaceLock,signal?{signal}:{},async()=>{
        const root=await workspace();
        const key=project.normalize("NFC").toUpperCase();
        for await(const name of root.keys()){
            if(name.normalize("NFC").toUpperCase()===key){
                throw new Error("同じ名前のプロジェクトがあります。別の名前を使用してください。");
            }
        }
        const projectFolder=await root.getDirectoryHandle(project,{create:true});
        let written=0,percent=0;
        try{
            signal?.throwIfAborted();
            notify(0);
            for(const entry of files){
                signal?.throwIfAborted();
                const {directory,name}=await locate(entry.name,true,anyFile);
                const source=await entry.stream();
                const progress=new TransformStream({transform(chunk,controller){
                    controller.enqueue(chunk);
                    written+=chunk.length;
                    const next=Math.min(99,Math.floor(written/total*100));
                    if(next!==percent){percent=next;notify(percent);}
                }});
                const destination=await directory.getFileHandle(name,{create:true});
                const writer=await destination.createWritable();
                await source.pipeThrough(progress).pipeTo(writer,{signal});
            }
            await validateGameProject(projectFolder);
            signal?.throwIfAborted();
            notify(100);
            return JSON.stringify({project,added:files.length});
        }catch(error){
            try{await root.removeEntry(project,{recursive:true});}
            catch(rollback){
                throw new Error("ZIP の取り込みに失敗し、作業ストレージの後処理が完了しませんでした。",{cause:rollback});
            }
            throw error;
        }
    });
}

async function copyFolder(entries,selectedCount){
    let added=0, existing=0;
    for(const {file,path} of entries){
        try {
            const copied=await navigator.locks.request("aigameengine-studio:"+path,async()=>{
                const {directory,name}=await locate(path,true,anyFile);
                try { await directory.getFileHandle(name);return false; }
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

function skipArchivePath(path){
    const segments=path.split("/");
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

async function validateGameProject(directory){
    let projectCount=0,hasGameSettings=false;
    for await(const [name,handle] of directory.entries()){
        if(handle.kind!=="file")continue;
        if(/\.csproj$/iu.test(name))projectCount++;
        if(name==="game.json")hasGameSettings=true;
    }
    if(projectCount>1)throw new Error("プロジェクト直下の .csproj は1つにしてください。");
    if(projectCount===0||!hasGameSettings){
        const missing=projectCount===0?(hasGameSettings?".csproj":".csproj と game.json"):"game.json";
        throw new Error("プロジェクト直下に "+missing+" がありません。ゲームプロジェクトをフォルダーまたは ZIP で取り込んでください。");
    }
}

export async function exportProject(project,notify,draftPath,draftText,draftRevision){
    if(!navigator.locks || typeof showSaveFilePicker!=="function"){
        throw new Error("このブラウザーでは ZIP を直接保存できません。ファイル保存に対応したブラウザーで開いてください。");
    }
    if(portablePath(project).length!==1)throw new Error("書き出すプロジェクトを開いてください。");
    let draft;
    if(draftPath!=null){
        const segments=pathSegments(draftPath);
        if(segments.length<2||segments[0]!==project||typeof draftText!=="string"||typeof draftRevision!=="string"){
            throw new Error("書き出すプロジェクト内の編集ファイルを指定してください。");
        }
        const bytes=encoder.encode(draftText);
        if(bytes.length>textLimit)throw new Error("このファイルはテキスト編集の上限である 4 MiB を超えています。");
        draft=new File([bytes],segments.at(-1));
    }
    // ルートだけを確認し、保存ダイアログを開く前に不足を知らせる。
    const directory=await (await workspace()).getDirectoryHandle(project);
    await validateGameProject(directory);
    let target;
    try{
        target=await showSaveFilePicker({suggestedName:project+".zip",types:[{description:"ZIP",accept:{"application/zip":[".zip"]}}]});
    }catch(error){
        if(error.name==="AbortError")return false;
        throw error;
    }
    await archiveProject(directory,project,target,notify,draft,draftPath,draftRevision);
    return true;
}

async function archiveProject(directory,project,target,notify,draft,draftPath,draftRevision){
    await navigator.locks.request(workspaceLock,async()=>{
        await validateGameProject(directory);
        const entries=[];
        const paths=new Set();
        let includedDraft=false;
        async function visit(directory,prefix){
            for await(const [name,handle] of directory.entries()){
                const path=prefix+"/"+name;
                if(handle.kind==="directory"){
                    if(!skippedFolders.has(name.toLowerCase()))await visit(handle,path);
                }else if(!skipArchivePath(path)){
                    portablePath(path);
                    const key=path.normalize("NFC").toUpperCase();
                    if(paths.has(key))throw new Error(path+" は ZIP 内でほかのファイルと同じ名前になります。");
                    paths.add(key);
                    if(draft&&path===draftPath){
                        if((await readFile(handle)).revision!==draftRevision){
                            throw new Error("編集元のファイルが変更されています。編集内容を退避してから、対象ファイルを開き直してください。");
                        }
                        entries.push({path,file:draft});
                        includedDraft=true;
                    }else{
                        entries.push({path,file:await handle.getFile()});
                    }
                }
            }
        }
        await visit(directory,project);
        if(draft&&!includedDraft)throw new Error("編集中のファイルが ZIP の書き出し対象にありません。");
        if(entries.length===0)throw new Error("書き出すファイルがありません。");
        entries.sort((a,b)=>a.path<b.path?-1:a.path>b.path?1:0);
        let percent=-1;
        await writeZip(entries,await target.createWritable(),(written,total)=>{
            const next=Math.floor(written/total*100);
            if(next!==percent){percent=next;notify(percent);}
        });
    });
}

export async function playtestProject(project,endpoint,notify){
    if(!navigator.locks||portablePath(project).length!==1)throw new Error("実行するプロジェクトを開いてください。");
    const url=new URL(endpoint);
    if(url.origin!==location.origin||url.hostname!=="127.0.0.1")throw new Error("ローカルの Studio ホストを開いてください。");
    const headers={"X-Aige-Studio":"playtest"};
    const available=await fetch(url,{method:"HEAD",headers,signal:AbortSignal.timeout(8000)});
    if(available.status!==204)throw new Error("この Studio の配信先にはゲームのビルドホストがありません。");
    return navigator.locks.request("aige-studio-playtest-upload",async()=>{
        const root=await navigator.storage.getDirectory();
        const prefix=".aige-playtest-";
        for await(const [name,entry] of root.entries()){
            if(entry.kind==="file"&&name.startsWith(prefix)&&name.endsWith(".zip"))await root.removeEntry(name);
        }
        const directory=await (await workspace()).getDirectoryHandle(project);
        const name=prefix+crypto.randomUUID()+".zip";
        const target=await root.getFileHandle(name,{create:true});
        try{
            await archiveProject(directory,project,target,notify);
            const response=await fetch(url,{method:"POST",headers:{...headers,"Content-Type":"application/zip"},
                body:await target.getFile(),signal:AbortSignal.timeout(15*60*1000)});
            if(response.status===429)throw new Error("別のゲームをビルド中です。");
            if(response.status!==200&&response.status!==400&&response.status!==422)throw new Error(`実行ホストとの通信に失敗しました（HTTP ${response.status}）。`);
            return await response.text();
        }finally{await root.removeEntry(name);}
    });
}

async function readBinary(path,extension,limit) {
    try{
        const {directory,name}=await locate(path,false,extension);
        const file=await (await directory.getFileHandle(name)).getFile();
        if(file.size>limit)throw new Error(`プレビューの上限 ${limit/1024/1024} MiB を超えています。`);
        return {bytes:new Uint8Array(await file.arrayBuffer())};
    }catch(error){
        if(error.name==="NotFoundError")return null;
        throw error;
    }
}

export const readGlb=(path,thumbnail=false)=>readBinary(path,assetPath,thumbnail?thumbnailLimit:assetLimit);
export const readPreviewImage=path=>readBinary(path,imagePath,thumbnailLimit);

export const glbBytes=asset=>asset.bytes;
