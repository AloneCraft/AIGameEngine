# 番号のない 1965 年の本を、1970 年の本の「1965 年（組替）」の値と順番で合わせる
import os,sys,pickle; S=os.environ['READING_ROOT']+'/'; sys.path.insert(0,os.path.dirname(os.path.abspath(__file__))); import align as A
R=[list(r) for r in pickle.load(open(S+'ocr/k65_res.pkl','rb')) if r[2]>=605 and (r[4] is not None or r[5] is not None)]
r70=A.解く('k70',False)[0]
def 県ごと():
    pos=0; st=[]
    for p in range(1,47):
        T=A.e[f'1965,{p:02d}000']; T0=A.e[f'1960,{p:02d}000']
        i=next((i for i in range(pos,len(R)-3) if R[i][4]==T or R[i][5]==T0 or (R[i][4] and A.差(str(R[i][4]),str(T))<=1 and R[i+1][4] and R[i+2][4] and R[i+1][4]+R[i+2][4]==T)),None)
        if i is None: print('県がない',p); continue
        st.append((p,i)); pos=i+3
    return st
if __name__=='__main__':
    st=県ごと(); 合計=0; 無=0
    for n,(p,i) in enumerate(st):
        rows=R[i:(st[n+1][1] if n+1<len(st) else len(R))]
        want={c:v[1] for c,v in r70[p].items() if c!='段'}; A1={}
        for x in rows: A1.setdefault(x[4],x)
        miss=[c for c,v in want.items() if v not in A1]; 合計+=len(want); 無+=len(miss)
        print(p,'市町村',len(want),'値が見つからない',len(miss),[(c,want[c]) for c in miss] if p!=23 else '') if p in(1,17,33,23,46) else None
    print(合計,無)
