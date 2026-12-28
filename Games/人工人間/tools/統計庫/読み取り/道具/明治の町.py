"""ウィキペディアの記事「国勢調査以前の日本の人口統計」から、明治と大正の町の人口を抜き出し、今の市に結び付けて CSV に書く。

使い方: python3 -I 明治の町.py <記事の HTML> <今の市の一覧の CSV（地域コード、県、名）> <書き出す CSV>
今の市の一覧は、封印した市を除いた全国のデータベースから書き出す。同じ県に、同じ名の今の市が 1 つだけある町を使う。
値は画面に出さない。
"""
import collections,csv,html,pathlib,re,sys

文=pathlib.Path(sys.argv[1]).read_text(encoding='utf-8')
版=re.search(r'"wgRevisionId":(\d+)',文)[1]
文=re.sub(r'<style.*?</style>|<sup.*?</sup>','',文,flags=re.S)
表たち=[[[html.unescape(re.sub(r'\s+',' ',re.sub('<[^>]+>',' ',欄))).strip() for 欄 in re.findall(r'<t[hd][^>]*>(.*?)</t[hd]>',行,re.S)] for 行 in re.split(r'<tr[^>]*>',一つ)[1:]] for 一つ in re.findall(r'<table.*?</table>',文,re.S)]

def 数(文):
    文=文.replace(',','')
    return int(文) if re.fullmatch(r'\d+',文) else None

今={}
for 行 in csv.DictReader(open(sys.argv[2],encoding='utf-8')): 今[行['県'],re.sub('市$','',行['名'])]=行['地域コード']
県の名={県 for 県,_ in 今}
def 今の県(文):
    文=re.sub('^東京府$','東京都',文)
    return '北海道' if 文.startswith('北海道') else 文

値=collections.defaultdict(dict)
重なり=set()
町=[一つ for 一つ in 表たち if 一つ and 一つ[0] and 一つ[0][0]=='市区・郡町村'][0]
見出し=町[0]
for 行 in 町[1:]:
    if len(行)<len(見出し): continue
    県=今の県(行[2])
    名=re.sub('[市区町村]$','',行[0].split(' ')[-1])
    コード=今.get((県,名))
    if コード is None: continue
    年ごと={}
    for 題,欄 in zip(見出し[3:],行[3:]):
        年=int(re.search(r'\((\d{4})年\)',題)[1])
        人=数(欄)
        if 人 is None: continue
        # 戸籍からの人口は、明治の終わりから大きな市で多すぎる。警察の調べがある年はそれを使い、1918 年は使わない。
        if 年==1918: continue
        if '警察署調査' in 題 or 年 not in 年ごと: 年ごと[年]=人
    for 年,人 in 年ごと.items():
        if 年 in 値[コード] and 値[コード][年]!=人: 重なり.add(コード)
        値[コード][年]=人
昔=[一つ for 一つ in 表たち if 一つ and 一つ[0] and 一つ[0][0]=='輻輳地・都邑'][0]
コードたち=collections.defaultdict(list)
for (県,名),コード in 今.items(): コードたち[名].append(コード)
国の県=collections.defaultdict(set)
for 行 in csv.DictReader(open(pathlib.Path(__file__).parents[2]/'帳簿'/'県と旧国.csv',encoding='utf-8')): 国の県[行['旧国']].add(行['地域コード'][:2])
分けた国={'磐城':'陸奥','岩代':'陸奥','陸前':'陸奥','陸中':'陸奥','羽前':'出羽','羽後':'出羽'}
for 行 in 昔[1:]:
    if len(行)<3 or 数(行[2]) is None: continue
    国=re.sub('国$','',行[1])
    合う=[コード for コード in コードたち[行[0]] if コード[:2] in 国の県[分けた国.get(国,国)]]
    if len(合う)==1 and 合う[0] in 値: 値[合う[0]][1873]=数(行[2])
with open(sys.argv[3],'w',encoding='utf-8',newline='') as 先:
    書く=csv.writer(先,lineterminator='\n')
    書く.writerow(['記事の版','地域コード','年','人'])
    使う={コード for コード in 値 if コード not in 重なり and 1920 in 値[コード] and len(値[コード])>2}
    for コード in sorted(使う):
        for 年 in sorted(値[コード]): 書く.writerow([版,コード,年,値[コード][年]])
print(len(使う),'の市。同じ名の町が 2 つあって外した市',len(重なり),'。1873 年の値がある市',sum(1873 in 値[コード] for コード in 使う))
