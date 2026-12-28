import os,sys,pickle,heapq,numpy as np; sys.path.insert(0,os.path.dirname(os.path.abspath(__file__)))
from lab import *
O=os.environ['READING_ROOT']+'/ocr/'
切=os.environ.get('SEG','seg'); 名=os.environ.get('NAME','')
OFF={'k75':(0,208,405,601,797,992),'k70':(0,213,414,616,821,1034),'k65':(0,209,405,606,804,1016),'k60':(0,212,428,616,820,1010),'k55':(0,216,414,616,822,1042)}
CODE={'k75':-704,'k70':-690,'k65':-711,'k60':-700,'k55':-700}
本={'k75':['000007915400','000007915401','000007915402'],'k70':['000007914954','000007914955','000007914956'],'k65':['000007917096','000007917097','000007917098'],'k60':['000007914891','000007914892'],'k55':['000007914623','000007914624','000007914625']}
def 学ぶ形(k):
    try: z=np.load(O+k+名+'_fit.npz'); return z['C'].astype(np.float32),z['L']
    except FileNotFoundError: return None
def 距離(k,X):
    d=当てる(k,X); z=学ぶ形(k)
    if z is not None:
        C,L=z; X=X.reshape(len(X),-1).astype(np.float32)/255
        e=(X**2).sum(1)[:,None]+(C**2).sum(1)[None]-2*X@C.T
        for i in range(10): d[:,i]=e[:,L==i].min(1)
    return d
def 候補(ds,n=40):
    # ds: 各文字の、数字 10 個への距離。安い順に、読み方を出す
    if len(ds)==0: return []
    o=[np.argsort(d[:10])[:10 if d[11]<d[:10].min() else 4] for d in ds]; c=[[float(d[j]-d[q[0]]) for j in q] for d,q in zip(ds,o)]
    h=[(0.,(0,)*len(ds))]; seen={h[0][1]}; r=[]
    while h and len(r)<n:
        v,t=heapq.heappop(h); r.append((v,int(''.join(str(o[i][j]) for i,j in enumerate(t))),t))
        for i in range(len(t)):
            if t[i]+1<len(o[i]):
                u=t[:i]+(t[i]+1,)+t[i+1:]
                if u not in seen: seen.add(u); heapq.heappush(h,(v+c[i][t[i]+1]-c[i][t[i]],u))
    return r
def 小数(ds,桁): return [(v,x/10**桁,t) for v,x,t in 候補(ds,12)]
def 欄に分ける(rows,base,ed,off,sh,k,key):
    out=[]
    right=[]
    for o in off:
        z=ed[np.abs(ed-(base+o))<34]
        if len(z)==0: right.append(base+o); continue
        m=max(range(int(base+o)-34,int(base+o)+35),key=lambda q:((np.abs(z-q)<4).sum(),-abs(q-base-o))); right.append(float(np.median(z[np.abs(z-m)<6])) if (np.abs(z-m)<6).any() else m)
    for ym,q in rows:
        cols=[]; q=[(t[0]-sh*(ym-1500),t[1]-sh*(ym-1500),t[2],t[3]) for t in q]
        for j,o in enumerate(off):
            e=right[j]; lo=(right[j-1]+25) if j else right[0]-150
            w=[t for t in q if lo<t[1]<e+9]; w=[t for t in w if t[2][11]>min(t[2][:11]) or t[2][:10].min()<130]; tri=[t for t in w if t[2][10]<t[2][:10].min()]; w=[t for t in w if t[2][10]>=t[2][:10].min()]
            w.sort(key=lambda t:-t[1]); keep=[]; last=e
            for t in w:
                if (last-t[1]>(20 if keep else 9)) : break
                keep.append(t); last=t[0]
            keep.reverse(); cols.append((keep,bool(tri)))
        e=right[0]+CODE[k]; w=[t for t in q if e-60<t[1]<e+7]; w=[t for t in w if t[2][:10].min()<t[2][10:].min()]
        code=''.join(K[int(t[2][:10].argmin())] for t in w)
        if cols[0][0] or cols[1][0]: out.append(dict(p=key,y=ym,code=code,cols=cols))
    return out
def 読む(k,f):
    R=pickle.load(open(f'{O}{切}/{f}.pkl','rb')); X=np.array([im for r in R for _,im in r[4]]); d=距離(k,X); i=0; H={}
    for p,side,s,ym,g in R:
        q=[]
        for c,im in g:
            q.append((c[0]+s*(c[1]+c[3])/2,c[2]+s*(c[1]+c[3])/2,d[i],i)); i+=1
        H.setdefault((int(p),side),[]).append((ym,q))
    out=[]; off=np.array(OFF[k])
    for key in sorted(H):
        rows=H[key]
        # 右端の候補：右の文字と 25 画素より離れた数字
        ed=[]
        for ym,q in rows:
            n=[t for t in q if t[2][:10].min()<min(t[2][10:])]
            ed+= [(t[1],ym) for a,t in enumerate(n) if a+1==len(n) or n[a+1][0]-t[1]>30]
        if len(ed)<20: continue
        ed=np.array(ed); ey=ed[:,1]-1500; ex=ed[:,0]
        def 点数(sh):
            h=np.bincount(np.round(ex-sh*ey).astype(int).clip(0)); return (np.convolve(h,[1,1,1]).astype(float)**2).sum()
        sh=max(np.arange(-0.012,0.0121,0.001),key=点数); ed=ex-sh*ey
        cand=[(b,sum((np.abs(ed-(b+o))<14).sum() for o in off)) for b in range(700,1300,2)]; top=max(z[1] for z in cand)
        # 欄が1つずれた置き方は、罫線を数字と見て点が並ぶ。点が近ければ、右の置き方を選ぶ
        峰=[]
        for b,c in sorted(cand,key=lambda z:-z[1]):
            if c>=0.55*top and all(abs(b-x)>60 for x,_ in 峰): 峰.append((b,c))
            if len(峰)==5: break
        if len(峰)>1 and k in('k60','k55'):
            # 計算が合う行の数で、欄の置き方を選ぶ
            試=[t for t in rows if sum(u[2][:10].min()<min(u[2][10:]) for u in t[1])>=12][2:26]
            def 合う数(b):
                n=0
                for r in 欄に分ける(試,b,ed,off,sh,k,key):
                    v=決める(r); n+=v is not None and (v[4]*2+v[5]+v[6])
                return n
            base,sc=max(峰,key=lambda z:合う数(z[0]))
        else:
            far=max(b for b,c in cand if c>=0.9*top); base,sc=max((z for z in cand if z[0]>=far-60),key=lambda z:z[1])
        if sc<20: continue
        out+=欄に分ける(rows,base,ed,off,sh,k,key)
    return out
def 決める(r):
    A,B,D,P,S,N=[[t[2] for t in c[0]] for c in r['cols']]; neg=r['cols'][2][1] or r['cols'][3][1]
    ca,cb,cd=候補(A),候補(B),候補(D); dd={}
    # 注の番号が、数字の前に付いてしまった時
    if len(B)>4: cb=cb+[(v+30,x,(None,)+t) for v,x,t in 候補(B[1:],10)]
    if len(A)>4: ca=ca+[(v+30,x,(None,)+t) for v,x,t in 候補(A[1:],10)]
    for v,x,t in cd: dd.setdefault(x,(v,t))
    pc=小数(P,1); ns=[(v,x) for v,x,t in 小数(N,1)]; ar=小数(S,2)
    best=None
    def 密(a): # 面積と密度との合い
        return any(abs(a/s-n)<=0.051+0.006*n/s for _,s,_ in ar[:6] if s for _,n in ns[:6])
    for va,a,ta in ca:
        for vb,b,tb in cb:
            df=abs(a-b); hit=dd.get(df); okd=hit is not None and (a==b or (a<b)==neg or r['cols'][2][1]!=r['cols'][3][1])
            okp=b>0 and any(abs(round(100*df/b,1)-x)<0.11 for _,x,_ in pc[:4])
            okn=密(a); s=okd*2+okp+okn; v=va+vb+(hit[0] if okd else 0); 罰=v+60*(not okd)+25*(not okp)+25*(not okn)
            c=(罰, v, a, b, okd, okp, okn, ta, tb, hit[1] if hit else None)
            if best is None or c[0]<best[0]: best=c
    return best
if __name__=='__main__':
    k=sys.argv[1]; 学=[]; tot=ok4=ok3=bad=0; res=[]
    for f in 本[k]:
        for r in 読む(k,f):
            b=決める(r);
            if b is None: res.append((f,r['p'],r['y'],r['code'],None,None,0,None)); continue
            s=int(b[4])*2+int(b[5])+int(b[6]); tot+=1; ok4+=s==4; ok3+=s==3; bad+=s<3
            res.append((f,r['p'],r['y'],r['code'],b[2],b[3],s,(b[4],b[5],b[6],round(b[1],1))))
            if s==4 and b[1]<40:
                for c,t in ((0,b[7]),(1,b[8]),(2,b[9])):
                    for g,j in zip(r['cols'][c][0],t):
                        if j is not None: 学.append((g[3],int(np.argsort(g[2][:10])[j]),f))
    print(k,'行',tot,'全部合う',ok4,'ほぼ合う',ok3,'合わない',bad); pickle.dump(res,open(O+k+名+'_res.pkl','wb'))
    if len(sys.argv)>2:
        from scipy.cluster.vq import kmeans2
        im={f:np.array([im for r in pickle.load(open(f'{O}{切}/{f}.pkl','rb')) for _,im in r[4]]) for f in 本[k]}
        C=[];L=[]
        for q in range(10):
            Z=np.array([im[f][i] for i,l,f in 学 if l==q]).reshape(-1,560)/255.; m=min(24,len(Z)//8); c,l=kmeans2(Z,m,iter=20,minit='++',seed=1); n=np.bincount(l,minlength=m); c=c[n>4]; C.append(c); L+= [q]*len(c)
        np.savez(O+k+名+'_fit.npz',C=np.vstack(C),L=np.array(L)); print('覚えた字',len(学))
