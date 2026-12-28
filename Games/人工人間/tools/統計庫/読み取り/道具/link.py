# 番号のない本の行を、1 つ新しい年の区域の人口と結び付ける
import os,sys,csv,pickle,itertools,json; S=os.environ['READING_ROOT']+'/'
from collections import Counter,defaultdict
e=json.load(open(S+'ocr/exp.json'))['県']; 頭={'k60':600,'k55':700}; 年={'k60':(1960,1955),'k55':(1955,1950),'k65':(1965,1960)}
def 行(k):
    R=[list(r) for r in pickle.load(open(S+f'ocr/{k}_res.pkl','rb')) if r[2]>=頭[k] and r[4] and r[5]]
    return R
def 県の始まり(k,R):
    y,z=年[k]; st={}; pos=0
    for p in range(1,47):
        T,T0=e[f'{y},{p:02d}000'],e[f'{z},{p:02d}000']
        i=next((i for i in range(pos,len(R)-3) if (R[i][4]==T)+(R[i][5]==T0)>=1 and abs(R[i][4]/T-1)<.2 or (i+2<len(R) and R[i][4]+R[i+1][4]==T and i>pos+5)),None)
        if i is None: print('県がない',k,p); continue
        st[p]=i; pos=i+3
    return st
def 見出し(R,i,j):
    # 続く行の和になっている行（県、市部、郡部、郡）
    H={}; q=i
    while q<j:
        a=b=0
        for t in range(q+1,min(j,q+60)):
            a+=R[t][4]; b+=R[t][5]
            if a>R[q][4]: break
            if a==R[q][4] and (t>q+1 or b==R[q][5]):
                H[q]=(t,b==R[q][5]); break
        q+=1
    return H
def つなぐ(want,rows,H,最大=4):
    # want: [(名, 値)]（並び順）、rows: 行の番号→(A,B,点)。戻り値: 名→(行の番号たち, 方法)
    got={}; used=set(H); last=-1; ids=sorted(rows)
    by=defaultdict(list)
    for q in ids:
        if q not in used: by[rows[q][0]].append(q)
    # 1. 値がただ 1 つ同じ行
    cnt=Counter(v for _,v in want)
    for n,v in want:
        if len(by[v])==1 and cnt[v]==1: got[n]=(by[v][0],); used.add(by[v][0])
    # 2. 同じ値が 2 つ以上：順番で選ぶ
    names=[n for n,_ in want]; W=dict(want)
    def 近所(x):
        lo=max((got[m][0] for m in names[:x] if m in got and len(got[m])==1),default=ids[0]-1); hi=min((got[m][0] for m in names[x+1:] if m in got and len(got[m])==1 and got[m][0]>lo),default=ids[-1]+1)
        return lo,hi
    for x,(n,v) in enumerate(want):
        if n in got: continue
        c=[q for q in by[v] if q not in used]
        if c:
            lo,hi=近所(x); q=min(c,key=lambda q:0 if lo<q<hi else min(abs(q-lo),abs(q-hi))); got[n]=(q,); used.add(q)
    # 3. 足し算。町村の数が少ない組から、候補がただ 1 つの物だけを決め、残りを減らしながら繰り返す
    方=dict.fromkeys(got,'同じ人口')
    for m in range(2,最大+1):
        変=True
        while 変:
            変=False
            for x,(n,v) in enumerate(want):
                if n in got or not v: continue
                lo,hi=近所(x); un=[q for q in ids if q not in used and rows[q][0]<v]
                近=[q for q in un if lo-25<=q<=hi+25] if m>2 else un
                if len(近)>(40 if m==3 else 24) and m>2: 近=sorted(近,key=lambda q:min(abs(q-lo),abs(q-hi)))[:40 if m==3 else 24]
                f=[t for t in itertools.combinations(近,m) if sum(rows[q][0] for q in t)==v]
                if len(f)>1:
                    # 続いて並ぶ組を選ぶ
                    f.sort(key=lambda t:t[-1]-t[0]); f=f[:1] if f[0][-1]-f[0][0]<=m+1 and f[1][-1]-f[1][0]>2*m+4 else f
                if len(f)==1: got[n]=f[0]; used|=set(f[0]); 方[n]='町村の合計'; 変=True
    return got,方,used
def 残りをつなぐ(codes,W,目安,rows,got,方,used,名前順):
    # W: 分かっている値、目安: 新しい年の値。境界が少し変わった町と、値が分からない町を、並び順で結び付ける
    ids=sorted(rows); 比={}
    def 近所(x):
        lo=max((got[m][0] for m in 名前順[:x] if m in got and len(got[m])==1),default=ids[0]-1); hi=min((got[m][0] for m in 名前順[x+1:] if m in got and len(got[m])==1 and got[m][0]>lo),default=ids[-1]+1); return lo,hi
    for x,n in enumerate(名前順):
        if n in got or not W.get(n): continue
        lo,hi=近所(x); v=W[n]
        c=[q for q in ids if q not in used and abs(rows[q][0]/v-1)<0.04 and rows[q][2]>=3 and (lo<q<hi or v>40000)]
        if len(c)==1: got[n]=(c[0],); used.add(c[0]); 方[n]='境界の変更を比で直した'
    x=0
    while x<len(名前順):
        if 名前順[x] in got: x+=1; continue
        y=x
        while y<len(名前順) and 名前順[y] not in got: y+=1
        lo,hi=近所(x); hi=near=近所(y-1)[1]; un=[q for q in ids if q not in used and lo<q<hi and rows[q][2]>=3]; g=名前順[x:y]
        if len(un)==len(g) and hi-lo<30 and all(0.6<rows[q][0]/max(1,W.get(n) or 目安[n])<1.6 for q,n in zip(un,g)):
            for q,n in zip(un,g): got[n]=(q,); used.add(q); 方[n]='並び順で決めた'
        x=y
if __name__=='__main__':
    k=sys.argv[1]; R=行(k); st=県の始まり(k,R); print(len(R),len(st)); ps=sorted(st)
    H=見出し(R,0,len(R)); print('見出し',len(H),'2 つの年とも合う',sum(b for _,b in H.values()))
