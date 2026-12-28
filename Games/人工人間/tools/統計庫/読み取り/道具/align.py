import os
import sys,pickle,json,functools
S=os.environ['READING_ROOT']+'/ocr/'
e=json.load(open(S+'exp.json'))['県']; codes=json.load(open(S+'codes.json'))
# 沖縄県の 1972 年 5 月より前の移り変わりは、公式の一覧にない
codes['1970']=sorted((set(codes['1970'])-{'47210','47359','47360'})|{'47307','47342','47316','47317'})
codes={y:sorted(set(c)|{'23206'}) for y,c in codes.items()}  # 封印した市。値は画面に出さない
import csv
目={(a,int(b),c):[int(x),int(y)] for a,b,c,x,y in list(csv.reader(open(os.path.dirname(os.path.abspath(__file__))+'/目で読んだ.csv',encoding='utf-8')))[1:]}
年={'k75':(1975,1970),'k70':(1970,1965),'k65':(1965,1960)}; 始={'k75':700,'k70':690,'k65':605}
政令={'01100','13100','14100','14130','23100','26100','27100','28100','40100','40130'}
無い区={1970:('011','1413','4013','341'),1975:('341',)}
def 差(a,b):
    @functools.lru_cache(None)
    def f(i,j):
        if i==len(a): return len(b)-j
        if j==len(b): return len(a)-i
        return min(f(i+1,j)+1,f(i,j+1)+1,f(i+1,j+1)+(a[i]!=b[j]))
    return f(0,0)
import math
_近=None
def 近い値(k):
    global _近
    if _近 is None:
        _近={}; _近['k75']=json.load(open(S+'p1980.json')); _近['k70']={}
        r=解く('k75',False)[0]; _近['k70']={f'{p:02d}{c}':v[1] for p in r for c,v in r[p].items() if c!='段' and v[1] and v[1]>0}; 並べる.cache_clear()
    return _近[k]
@functools.lru_cache(None)
def 並べる(k,見せる=True):
    y1,y0=年[k]; R=[list(r) for r in pickle.load(open(S+k+'_res.pkl','rb')) if r[2]>=始[k] and (r[4] is not None or r[5] is not None)]
    近=近い値(k); C=codes[str(y1)]; out={}; rep=[]; st=[]; pos=0
    # 県の始まり
    for p in range(1,48):
        T=e.get(f'{y1},{p:02d}000'); T0=e.get(f'{y0},{p:02d}000')
        if T is None: continue
        i=next((i for i in range(pos,len(R)) if R[i][4] is not None and (R[i][4]==T or (差(str(R[i][4]),str(T))<=1 and R[i][3].lstrip('0')==str(p) and i+3<len(R)) or R[i][5]==T0) or (i+3<len(R) and None not in(R[i+1][4],R[i+2][4]) and R[i+1][4]+R[i+2][4]==T)),None)
        if i is None: rep.append((p,'県の行がない'))
        else: st.append((p,i,T)); pos=i+3
    for n,(p,i,T) in enumerate(st):
        P=f'{p:02d}'; end=st[n+1][1] if n+1<len(st) else len(R)
        rows=R[i+1:min(end,i+330)]
        exp=['市部','郡部']; cs=[c[2:] for c in C if c[:2]==P and not c.startswith(無い区.get(y1,('x',)))]; g0=None
        prev=299
        for c in cs:
            if int(c)>=300:
                exp+=[f'{g}*' for g in range((prev//10+1)*10,int(c)+1,10) if f'{g}' not in cs and (g//20*20!=g or True)]; prev=int(c)
            exp.append(c)
        N,M=len(rows),len(exp); INF=1e9
        D=[[INF]*(M+1) for _ in range(N+1)]; B=[[None]*(M+1) for _ in range(N+1)]; D[0][0]=0
        ref={c:近.get(P+c) for c in cs}; cur=None
        for x in exp:
            if x.endswith('*'): cur=x; ref[x]=0
            elif cur and x.isdigit():
                for g in [cur]: ref[g]+=ref.get(x) or 0
        def 遠(r,x):
            v=ref.get(x)
            if not v or r[4] is None or r[6]<3: return 0
            z=abs(math.log(max(r[4],1)/v)); return min(3,max(0,z-0.15)*4)
        def 合(r,x):
            c=r[3]
            if x.isdigit(): return 遠(r,x)+合2(c,x)
            return 合2(c,x)
        def 合2(c,x):
            if x in('市部','郡部'): return 0 if len(c)<2 else 1.5
            x=x.rstrip('*'); return 差(c,x)*(1.0 if len(c)==3 else 0.6)
        for a in range(N+1):
            for b in range(M+1):
                v=D[a][b]
                if v>=INF: continue
                if a<N:
                    if b<M:
                        w=v+合(rows[a],exp[b])
                        if w<D[a+1][b+1]: D[a+1][b+1]=w; B[a+1][b+1]='合'
                    w=v+(0.02 if b==M else 1.2 if rows[a][6]<3 else 2.5)
                    if w<D[a+1][b]: D[a+1][b]=w; B[a+1][b]='余'
                if b<M:
                    w=v+((0.3 if int(exp[b][:-1])%20==0 else 0.05) if exp[b].endswith('*') else 1.6 if exp[b][0]=='1' else 3.0)
                    if w<D[a][b+1]: D[a][b+1]=w; B[a][b+1]='欠'
        a,b=N,M; got={}
        while a or b:
            m=B[a][b]
            if m=='合': a-=1;b-=1; got[exp[b]]=rows[a]
            elif m=='余': a-=1
            else: b-=1
        out[p]=(R[i],exp,got)
    return out,rep
_郡=None
def 郡の全部():
    global _郡
    if _郡 is None:
        _郡=set()
        for k in ('k75','k70'):
            for p,(h,exp,got) in 並べる(k)[0].items(): _郡|={(p,c) for c in got if c.endswith('*') and got[c] and 差(got[c][3],c[:-1])<=0}
    return _郡
def 解く(k,見せる=True):
    近い値(k)
    al,rep=並べる(k); y1,y0=年[k]; 郡=郡の全部(); res={}; 直=[]; bad=[(p,m,None) for p,m in rep]
    def 似(a,b): return b is not None and b>=0 and (a is None or 差(str(a),str(b))<=2)
    for p,(head,exp,got0) in al.items():
        got=dict(got0)
        val={c:[got[c][4],got[c][5]] if c in got else [None,None] for c in exp}; sc={c:(got[c][6],got[c][7][3] if got[c][7] else 99) if c in got else (0,99) for c in exp}
        for c in exp:
            if (k,p,c) in 目: val[c]=list(目[k,p,c]); sc[c]=(9,0); got.setdefault(c,None)
        TT=[e[f'{y1},{p:02d}000'],e.get(f'{y0},{p:02d}000')]
        if TT[1] is None or head[6]==4: TT[1]=head[5]
        secs=[]; city=[c for c in exp if c.isdigit() and int(c)<300]; ward=[]
        # 区を持つ市。市の行のすぐ後に区が並ぶ（100 の後に 101 など）
        des=[c for c in city if f'{p:02d}{c}' in 政令]
        for x in des:
            w=[d for d in city if d[0]=='1' and int(x)<int(d)<min([int(z) for z in des if int(z)>int(x)]+[200])]; ward+=w; secs.append((x,w))
        guns=[c for c in exp if c.endswith('*')]; cur=None; G=[]
        for c in exp:
            if c in('市部','郡部') or (c.isdigit() and int(c)<300): continue
            if c.endswith('*'):
                if c in got or (p,c) in 郡 or (k,p,c) in 目:
                    G.append([c,[]])
            elif G: G[-1][1].append(c)
            else: bad.append((p,f'{c} の郡が分からない',None))
        G=[g for g in G if g[1]]
        secs=[('県',['市部','郡部']),('市部',[c for c in city if c not in ward])]+secs+[('郡部',[g[0] for g in G])]+[(g[0],g[1]) for g in G]
        for q in (0,1):
            for t,ms in secs:
                tv=TT[q] if t=='県' else val[t][q]
                mv=[val[m][q] for m in ms]
                miss=[m for m in ms if val[m][q] is None]
                if tv is None and not miss: val[t][q]=sum(mv); 直.append((p,t,q,None,sum(mv))); continue
                if tv is None or len(miss)>1:
                    if t not in des: bad.append((p,f'{t} の{q} 読めない行が {miss}',None))
                    continue
                if len(miss)==1: v=tv-sum(x or 0 for x in mv); (直 if v>=0 else bad).append((p,miss[0],q,None,v)); val[miss[0]][q]=v; continue
                df=tv-sum(mv)
                if df==0: continue
                弱=[m for m in ms if sc[m][0]<=1]
                if len(弱)==1 and val[弱[0]][q]+df>0 and (t=='県' or sc[t][0]>=3): 直.append((p,弱[0],q,val[弱[0]][q],val[弱[0]][q]+df)); val[弱[0]][q]+=df; continue
                # 1 つだけ直して合うか。見た目が近く、もとの答え合わせが弱い物から
                cand=[(sc[m][0]-sc[m][1]/100,m,val[m][q]+df) for m in ms if 似(val[m][q],val[m][q]+df)]
                if t!='県' and 似(tv,tv-df): cand.append((sc[t][0]-sc[t][1]/100,t,tv-df))
                cand.sort(key=lambda z:z[0])
                if cand and cand[0][0]<=3.5 and (len(cand)==1 or cand[1][0]>cand[0][0]+0.3): 直.append((p,cand[0][1],q,val[cand[0][1]][q],cand[0][2])); val[cand[0][1]][q]=cand[0][2]
                else: bad.append((p,f'{t} の{q} 差 {df} 候補 {[(round(c[0],1),c[1]) for c in cand][:4]}',None))
        for c in ward: val.pop(c,None)
        res[p]={c:tuple(val[c]) for c in exp if c.isdigit() and c in val}
        res[p]['段']=secs
    if 見せる:
        隠=lambda x:x[0]!=23
        print(k,'県',len(res),'市区町村',sum(len(v)-1 for v in res.values()),'直した数',len(直),'残り',len(bad),'（うち愛知',sum(x[0]==23 for x in bad),'）');
        for b in filter(隠,bad): print('  残り',b[:2] if b[2] is None else b)
    return res,直,bad
if __name__=='__main__':
    for k in sys.argv[1:]: 解く(k)
