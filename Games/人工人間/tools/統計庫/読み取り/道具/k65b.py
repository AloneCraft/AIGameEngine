import sys,csv,os,itertools; S=os.environ['READING_ROOT']+'/'; sys.path.insert(0,os.path.dirname(os.path.abspath(__file__))); import align as A, k65 as K
from collections import Counter
R=K.R; r70=K.r70; st=dict(K.県ごと())
if 13 not in st:
    w={v[1] for c,v in r70[13].items() if c!='段'}; i=min(i for i in range(st[12]+60,st[14]) if sum(R[q][4] in w for q in range(i,min(i+30,len(R))))>=14); st[13]=max(st[12]+3,i-4)
全={}; order=sorted(st); out=[]; 残=[]
for n,p in enumerate(order):
    i=st[p]; j=st[order[n+1]] if n+1<len(order) else len(R)
    rows=R[i:j]; want=[(c,v[1]) for c,v in r70[p].items() if c!='段' and not(p==13 and c=='421')]; want.sort()
    got={}; used=set(); last=-1
    for c,v in want:
        k=[q for q in range(len(rows)) if rows[q][4]==v and q not in used]
        k2=[q for q in k if q>last-3] or k
        if k2:
            q=max(k2[:2]) if len(k2)>1 and rows[k2[0]][5]==rows[k2[1]][5] else k2[0]
            got[c]=(rows[q][5],'同じ人口'); used.add(q); last=max(last,q) if q-last<60 else last; got[c]+=(q,)
    cs=[c for c,_ in want]; W=dict(want)
    for x,(c,v) in enumerate(want):
        if c in got: continue
        lo=max([got[d][2] for d in cs[:x] if d in got and len(got[d])>2]+[-1]); hi=min([got[d][2] for d in cs[x+1:] if d in got and len(got[d])>2 and got[d][2]>lo]+[len(rows)])
        z=[q for q in range(lo+1,min(hi,lo+40)) if q not in used]
        # 1. 今の値の読み違い：前の年との差か、前の値だけが正しい行
        pick=None
        for q in z:
            r=rows[q]
            if r[4] is not None and r[5] and (A.差(str(r[4]),str(v))<=1 and r[6]<4 or r[6]<=2 and str(v).endswith(str(r[4])) and 0.3<r[5]/v<3): pick=(q,r[5],'似た数字'); break
        # 2. いくつかの町村の合計
        if pick is None and v>0:
            un=[q for q in range(len(rows)) if q not in used and rows[q][4] and rows[q][4]<v and rows[q][5]]
            for m in (2,3,4):
                near=un if m==2 else [q for q in un if abs(q-lo)<60][:28]
                f=[t for t in itertools.combinations(near,m) if sum(rows[q][4] for q in t)==v]
                if len(f)==1: pick=(f[0],sum(rows[q][5] for q in f[0]),'町村の合計'); break
        if pick is None and v>0:
            un=[q for q in range(len(rows)) if q not in used and rows[q][6]>=3 and rows[q][4] and rows[q][5] and abs(rows[q][4]/v-1)<0.02 and (q in z or v>20000)]
            if len(un)==1: q=un[0]; pick=(q,round(rows[q][5]*v/rows[q][4]),'境界の変更を比で直した')
        if pick is None: 残.append((p,c,v,[(rows[q][4],rows[q][5],rows[q][6]) for q in z][:5])); continue
        if pick[2]=='町村の合計': used|=set(pick[0]); got[c]=(pick[1],pick[2])
        else: used.add(pick[0]); got[c]=(pick[1],pick[2],pick[0])
    s=sum(got[c][0] or 0 for c in got); T=A.e[f'1960,{p:02d}000']; miss=[c for c in cs if c not in got]; 比=sum(g[1].startswith('境界') for g in got.values())
    弱=[c for c in got if len(got[c])>2 and (rows[got[c][2]][6]<3 or got[c][0]is None)]
    if len(miss)==1 and T>s and abs((T-s)/W[miss[0]]-1)<0.5 and not 弱: got[miss[0]]=(T-s,'足し算から決めた'); s=T
    elif not miss and s!=T and len(弱)==1: c=弱[0]; got[c]=((got[c][0] or 0)+T-s,'足し算から決めた'); s=T
    全[p]=(got,W,T-s,len(cs)-len(got),弱)
    if p!=23: out.append((p,len(want)-len(got),T-s))
if __name__=='__main__':
    print(out); print(len(残));
    for x in 残:
        if x[0]!=23: print(x[0],x[1],x[2],x[3][:2])
