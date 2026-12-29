# 同じページを違う強さで切り出して読んだ結果から、行ごとに一番計算が合う物を選ぶ
import os,pickle,sys; O=os.environ['READING_ROOT']+'/ocr/'
k=sys.argv[1]; 全={}
for n in sys.argv[2:]:
    for r in pickle.load(open(O+k+n+'_res.pkl','rb')): 全.setdefault((r[0],r[1]),[]).append(r)
def 点(r): return (r[6],-(r[7][3] if r[7] else 999))
out=[]
for key in sorted(全):
    rs=sorted(全[key],key=lambda r:r[2]); g=[]
    for r in rs:
        if g and r[2]-g[-1][0][2]<10: g[-1].append(r)
        else: g.append([r])
    # 2 つ以上の切り出しに出てきた行だけを使う
    for x in g:
        b=max(x,key=点)
        if len(x)>1 or b[6]>=3: out.append(b)
from collections import Counter
print(k,'行',len(out),Counter(r[6] for r in out)); pickle.dump(out,open(O+k+'_res.pkl','wb'))
