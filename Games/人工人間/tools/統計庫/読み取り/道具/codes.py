# 1970 年と 1975 年の 10 月 1 日にあった市区町村の番号を、1980 年の番号と合併の一覧から作る
import os
import csv,json
S=os.environ['READING_ROOT']+'/ocr/'; e=json.load(open(S+'exp.json')); mv=[r for r in csv.reader(open(os.path.dirname(os.path.abspath(__file__))+'/../../帳簿/廃置分合.csv',encoding='utf-8'))][1:]
from collections import defaultdict
def 時(d):
    now=set(e['市'])
    ev=defaultdict(list)
    for r in mv:
        if d<r[0]<='1980-10-01': ev[r[0]].append(r)
    for day in sorted(ev,reverse=True):
        old={r[1] for r in ev[day]}; new={r[2] for r in ev[day]}
        # 先が、編入なら残り、新設なら前はなかった。新設かどうかは元の一覧の文で見る
        for c in new-old:
            if (day,c) in made: now.discard(c)
        now|=old
    return now
import re
made=set()
for r in list(csv.reader(open(os.environ['READING_ROOT']+'/合併の一覧.csv',encoding='utf-8')))[1:]:
    for t in r[7].split('\n'):
        t=t.strip()
        if t.endswith('に編入'): continue
        for c in re.findall(r'(\d{5})',t.split('が',1)[-1] if 'が' in t else t.split('の',1)[-1]): made.add((r[6],c))
out={y:sorted(時(y+'-10-01')) for y in('1970','1975')}
json.dump(out,open(S+'codes.json','w')); print({y:len([c for c in v if int(c[2:])>=200 or 1]) for y,v in out.items()})
