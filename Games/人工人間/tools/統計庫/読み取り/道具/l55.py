import os,sys,pickle; S=os.environ['READING_ROOT']+'/'; sys.path.insert(0,os.path.dirname(os.path.abspath(__file__))); from link import *
結,R6,H6,st6=pickle.load(open(S+'ocr/link60.pkl','rb')); k='k55'; R=行(k); st=県の始まり(k,R); H=見出し(R,0,len(R)); 良={q for h,(t,b) in H.items() if b for q in range(h+1,t+1)}
ps=sorted(st); 出={}; 表=[]; 方計=Counter()
def 範囲(p): return max((st[q] for q in ps if q<=p),default=0),min([st[q] for q in ps if q>p]+[len(R)])
for p in range(1,47):
    i,j=範囲(p); pp=f'{p:02d}'; o=結[p]; W65={}
    q6=sorted({(q,n) for n,v in o.items() for q in v[3]}); want=[(q,R6[q][5]) for q,_ in q6 if R6[q][6]>=3 or q in {t for h,(u,b) in H6.items() if b for t in range(h+1,u+1)}]
    rows={q:(R[q][4],R[q][5],R[q][6]) for q in range(i,j)}
    got,方,used=つなぐ(want,rows,H); 名=[q for q,_ in q6]; 残りをつなぐ(名,dict(want),{q:R6[q][4] for q in 名},rows,got,方,used,名)
    方計.update(方.values()); out={}
    for n,v in o.items():
        t=v[3]
        if not t or any(q not in got for q in t): continue
        L=[x for q in t for x in got[q]]
        if not all(rows[x][2]>=3 or x in 良 for x in L): continue
        a=sum(rows[x][0] for x in L); b=sum(rows[x][1] for x in L)
        if not 0.6<b/a<1.6: continue
        比=v[1]/a; how='元の数' if a==v[1] else '比'
        out[n]=(v[1],round(b*比),how,tuple(L))
    miss=[n for n in o if n not in out]; T0=e[f'1950,{pp}000']; r=T0-sum(x[1] for x in out.values()); 出[p]=out
    if p!=23: 表.append((p,len(o),len(miss),r,sum(o[n][1] for n in miss),round(r/max(1,sum(o[n][1] for n in miss)),2)))
print('つながらない',sum(x[2] for x in 表)); [print(*x) for x in 表]; print(方計); pickle.dump(出,open(S+'ocr/link55.pkl','wb'))
