import os,sys,csv; S=os.environ['READING_ROOT']+'/'; sys.path.insert(0,os.path.dirname(os.path.abspath(__file__))); from link import *
def 値(本,y):
    d={}
    for r in csv.reader(open(S+'ocr/out/'+本,encoding='utf-8')):
        if r[1]==str(y) and r[2][:2]!='47': d[r[2]]=int(r[3])
    return d
k='k60'; R=行(k); st=県の始まり(k,R)
# 岐阜県のように頭の行が読めない県は、前の県の終わりから探す
W60=値('1965.csv',1960); W65=値('1970.csv',1965)
ps=sorted(st); H=見出し(R,0,len(R)); 良={q for h,(t,b) in H.items() if b for q in range(h+1,t+1)}; 結={}; 残=0; tot=0; 未=[]
def 範囲(p):
    a=max((st[q] for q in ps if q<=p),default=0); b=min([st[q] for q in ps if q>p]+[len(R)]); return a,b
for p in range(1,47):
    i,j=範囲(p); pp=f'{p:02d}'
    codes=sorted(c for c in W65 if c[:2]==pp)
    want=[(c,W60[c]) for c in codes if c in W60 and c[2]!='1' or c in W60 and c.endswith(('00','30'))]
    rows={q:(R[q][4],R[q][5],R[q][6]) for q in range(i,j)}
    got,方,used=つなぐ(want,rows,H); miss=[n for n,_ in want if n not in got]; tot+=len(want); 残+=len(miss)
    余=[q for q in rows if q not in used]
    名=[c for c in codes if c[2]!='1' or c.endswith(('00','30'))]; 残りをつなぐ(codes,W60,W65,rows,got,方,used,名)
    out={}
    for n,t in got.items():
        a=sum(rows[q][0] for q in t); b=sum(rows[q][1] for q in t); ok=all(rows[q][2]>=3 or q in 良 for q in t)
        if 方[n]=='境界の変更を比で直した': b=round(b*W60[n]/a); a=W60[n]
        if ok: out[n]=(a,b,方[n],t)
    miss=[n for n in 名 if n not in out]; T,T0=e[f'1960,{pp}000'],e[f'1955,{pp}000']; 結[p]=out
    ra=T-sum(o[0] for o in out.values()); rb=T0-sum(o[1] for o in out.values()); m=sum(W65[n] for n in miss)
    if len(miss)==1 and p!=23 and all(0.5<r/W65[miss[0]]<1.6 for r in(ra,rb)): out[miss[0]]=(ra,rb,'足し算から決めた',got.get(miss[0],())); miss=[]
    if p!=23: 未.append((p,len(名),len(miss),sum(n in got for n in miss),ra,rb,m,round(ra/m,2) if m else '',round(rb/m,2) if m else ''))
print(tot,'つながらない',sum(x[2] for x in 未)); [print(*x) for x in 未 if x[2] or x[4] or x[5]] if len(sys.argv)>1 else None
print(Counter(o[2] for d in 結.values() for o in d.values()))
import pickle; pickle.dump((結,R,H,st),open(S+'ocr/link60.pkl','wb'))
