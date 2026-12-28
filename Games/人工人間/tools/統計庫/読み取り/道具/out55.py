import os,sys,csv,pickle; S=os.environ['READING_ROOT']+'/'
from collections import Counter
結=pickle.load(open(S+'ocr/link60.pkl','rb'))[0]; 五=pickle.load(open(S+'ocr/link55.pkl','rb'))
def 読(本,y): return {r[2]:int(r[3]) for r in csv.reader(open(S+'ocr/out/'+本,encoding='utf-8')) if r[1]==str(y)}
W60=読('1965.csv',1960); 名={'同じ人口':'機械が読んだ','並び順で決めた':'並び順で決めた','境界の変更を比で直した':'境界の変更を比で直した','町村の合計':'町村の合計','足し算から決めた':'足し算から決めた'}
f=[]; 疑=[]; 捨てた=[]
import json; e=json.load(open(S+'ocr/exp.json'))['県']
for p in 結:
    # 県の人口を超える時は、並び順で決めた物を捨てる
    和=sum(x for c,x in ({c:v[0] for c,v in 結[p].items()}|{c:x for c,x in W60.items() if c[:2]==f'{p:02d}'}).items() if c[2]!='1' or c.endswith(('00','30')))
    if p!=21 and 和>e[f'1960,{p:02d}000']:
        捨=[c for c,v in 結[p].items() if v[2] in('並び順で決めた','足し算から決めた')]; print('捨てた',(p,和-e[f'1960,{p:02d}000'],[(c,結[p][c][:3]) for c in 捨]) if p!=23 else '',len(捨)); [結[p].pop(c) for c in 捨]
    for c,(a,b,m,_) in sorted(結[p].items()):
        if a<=0 or b<=0: continue
        直し=1
        if c in W60 and W60[c]>0 and a!=W60[c]:
            # 後の本の 1960 年の人口と違う時は、本の後で範囲が変わっている。1 割までの違いは比で直し、それより大きければ採らない
            直し=W60[c]/a
            if not 0.9<直し<1.11: 捨てた.append((c,a,W60[c],m)); continue
            a=W60[c]; b=round(b*直し); m='境界の変更を比で直した'
        if not 0.55<b/a<1.8: 疑.append((c,1955,b,a)); continue
        if c not in W60: f.append([1960,1960,c,a,名[m]])
        f.append([1960,1955,c,b,名[m]])
        if c in 五.get(p,{}):
            _,z,h,L=五[p][c]; z=round(z*直し)
            f.append([1955,1950,c,z,'境界の変更を比で直した' if h=='比' or m=='境界の変更を比で直した' else '町村の合計' if len(L)>1 else 名[m]])
            if not 0.72<z/b<1.35: 疑.append((c,1950,z,b,'採った'))
assert not any(x[2]=='23206' for x in f)
print('範囲が違うので採らない',len(捨てた),[x for x in 捨てた if x[0][:2]!='23']); print(Counter((x[1],x[4]) for x in f)); print([x for x in 疑 if x[0][:2]!='23'])
for y in(1960,1955):
    w=csv.writer(open(S+f'ocr/out/{y}.csv','w',encoding='utf-8',newline=''),lineterminator='\n'); w.writerow(['本の年','年','コード','人口','読み方']); w.writerows(x for x in f if x[0]==y)
