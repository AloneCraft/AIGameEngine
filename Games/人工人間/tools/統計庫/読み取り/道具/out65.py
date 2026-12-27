# 1965 年の本：行の計算か、郡の和で確かめられた 1960 年の値だけを書き出す
import sys,csv,os; S=os.environ['READING_ROOT']+'/'; sys.path.insert(0,os.path.dirname(os.path.abspath(__file__))); import align as A, k65b as K
from collections import Counter
R=K.R; 直=0; 確=set()
for i in range(len(R)):
    if not R[i][4] or not R[i][5]: continue
    a=0
    for j in range(i+1,min(i+45,len(R))):
        if not R[j][4]: break
        a+=R[j][4]
        if a>R[i][4]: break
        if a==R[i][4] and j>i+1:
            d=R[i][5]-sum(R[q][5] or 0 for q in range(i+1,j+1)); 弱=[q for q in range(i+1,j+1) if R[q][6]<4]
            if d and R[i][6]==4 and len(弱)==1 and (R[弱[0]][5] or 0)+d>0: R[弱[0]][5]=(R[弱[0]][5] or 0)+d; 直+=1; d=0; 確.add(弱[0])
            if d==0: 確|=set(range(i+1,j+1))
            break
print('郡の和で確かめた行',len(確),'直した',直)
f=[];g=[];落=Counter(); 県=[]
for n,p in enumerate(K.order):
    got,W,_,_,_=K.全[p]; i=K.st[p]; s=0; full=True
    for c,v in W.items():
        t=got.get(c)
        if t is None: 落['行がない']+=1; full=False; continue
        if len(t)>2:
            r=R[i+t[2]]; val=r[5] if t[1]!='境界の変更を比で直した' else (r[5] and round(r[5]*v/r[4]))
            ok=(r[6]>=3 and r[7] and r[7][0]) or (i+t[2]) in 確; how='機械が読んだ' if t[1]!='境界の変更を比で直した' else '境界の変更を比で直した'
        else: val=t[0]; ok=t[1]=='町村の合計'; how=t[1]
        if v and val and not 0.25<val/v<4: ok=False
        if not ok: 落['確かめられない']+=1; full=False; continue
        s+=val; (g if f'{p:02d}{c}'=='23206' else f).append([1965,1960,f'{p:02d}{c}',val,how])
    T=A.e[f'1960,{p:02d}000']; 県.append((p,full,None if p==23 else T-s))
    if not full and p!=23 and sum(1 for c in W if f'{p:02d}{c}' not in {x[2] for x in f})==1 and T>s:
        c=[c for c in W if f'{p:02d}{c}' not in {x[2] for x in f}][0]
        if 0.4<(T-s)/max(W[c],1)<2.5: f.append([1965,1960,f'{p:02d}{c}',T-s,'足し算から決めた'])
print(len(f),len(g),落,Counter(x[4] for x in f)); print('全部そろって和が合わない県',[(p,d) for p,u,d in 県 if u and d]); print('そろって合う県',sum(1 for p,u,d in 県 if u and d==0))
for d,z in ((S+'ocr/out',f),(S+'保管場所/読み取り',g)):
    w=csv.writer(open(f'{d}/1965.csv','w',encoding='utf-8',newline=''),lineterminator='\n'); w.writerow(['本の年','年','コード','人口','読み方']); w.writerows(z)
