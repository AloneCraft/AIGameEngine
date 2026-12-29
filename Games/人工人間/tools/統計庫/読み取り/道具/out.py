import sys,csv,os; S=os.environ['READING_ROOT']+'/'; sys.path.insert(0,os.path.dirname(os.path.abspath(__file__))); import align as A
for k,y in (('k75',1975),('k70',1970)):
    r,直,bad=A.解く(k,False); print(k,'残り',[(p,str(m)[:60]) for p,m,*_ in bad if p!=23],'愛知の残り',sum(p==23 for p,*_ in bad))
    直した={(p,m,q) for p,m,q,*_ in 直}; f=[];g=[]
    for p in sorted(r):
        for c,v in r[p].items():
            if c=='段': continue
            for q,yy in ((0,y),(1,A.年[k][1])):
                if (p,c,yy)==(13,'421',1965): continue  # 小笠原は、まだ調べられていない年
                how='画像を拡大して読んだ' if (k,p,c) in A.目 else '足し算から決めた' if (p,c,q) in 直した else '機械が読んだ'
                (g if f'{p:02d}{c}'=='23206' else f).append([y,yy,f'{p:02d}{c}',v[q],how])
    assert all(x[3] is not None and x[3]>=0 for x in f)
    for d,z in ((S+'ocr/out',f),(S+'保管場所/読み取り',g)):
        os.makedirs(d,exist_ok=True); w=csv.writer(open(f'{d}/{y}.csv','w',encoding='utf-8',newline=''),lineterminator='\n'); w.writerow(['本の年','年','コード','人口','読み方']); w.writerows(z)
    from collections import Counter; print(len(f),len(g),Counter(x[4] for x in f))
