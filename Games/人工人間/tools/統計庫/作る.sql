-- 元の層と帳簿から、そろえる層と窓口を作る。道具が「作る」のたびに、新しいデータベースで上から動かす。
-- 値は足し合わせも割り算もしない。割り当ては 埋める.sql の仕事である。

-- 比べるために、空白をなくし、全角の英数字と記号を半角にし、読点をカンマにする。元の文字は 元.見出し に残る。
create macro 鍵.整える(文) as regexp_replace(translate(文,'！＂＃＄％＆＇（）＊＋，－．／０１２３４５６７８９：；＜＝＞？＠ＡＢＣＤＥＦＧＨＩＪＫＬＭＮＯＰＱＲＳＴＵＶＷＸＹＺ［＼］＾＿｀ａｂｃｄｅｆｇｈｉｊｋｌｍｎｏｐｑｒｓｔｕｖｗｘｙｚ｛｜｝～〜、','!"#$%&''()*+,-./0123456789:;<=>?@ABCDEFGHIJKLMNOPQRSTUVWXYZ[\]^_`abcdefghijklmnopqrstuvwxyz{|}~~,'),'[\s　]','','g');

-- 番号、記号、注の印を外した、区分の名前。
create macro 鍵.注を外す(文) as regexp_replace(regexp_replace(文,'(\d\))+$',''),'^R\d_','');
create macro 鍵.区分の名(文) as case
    when 文='(卒業者)不詳' or 文 like '%\_(卒業者)不詳' escape '\' then '卒業者の不詳'
    when 文 like '%不詳' or 文 like '%「不詳」' then '不詳'
    when regexp_matches(文,'^(\d+_)?総数') then '総数'
    else regexp_replace(regexp_replace(文,'^(\d+_|[A-Z]_|[A-Z]|[ⅠⅡ]|\(\d+\))',''),'^(\(再掲\)|\(卒業者\)|\(就業者\)|うち)','') end;

-- 「15～19歳」は下限 15、上限 20。上限のない区分は、上限を空にする。
create macro 鍵.区間の文(文) as regexp_replace(regexp_replace(文,'^\d+_',''),'^(\(再掲\)|夫が|妻が|最年少の子供が)','');
create macro 鍵.区間の下限(文) as case
    when regexp_matches(鍵.区間の文(文),'^\d+(歳|万円)?未満$') then 0
    else try_cast(regexp_extract(鍵.区間の文(文),'^(\d+)(~\d*)?(歳|万円)?(以上)?$',1) as integer) end;
create macro 鍵.区間の上限(文) as case
    when regexp_matches(鍵.区間の文(文),'^\d+(歳|万円)?未満$') then cast(regexp_extract(鍵.区間の文(文),'\d+') as integer)
    when regexp_matches(鍵.区間の文(文),'以上$|~$') then null
    when regexp_matches(鍵.区間の文(文),'~\d') then cast(regexp_extract(鍵.区間の文(文),'~(\d+)',1) as integer)+1
    when regexp_matches(鍵.区間の文(文),'^\d+歳?$') then cast(regexp_extract(鍵.区間の文(文),'\d+') as integer)+1 end;
create macro 鍵.区間の種類(文) as case
    when 文 in('','-') or regexp_matches(文,'^(\d+_)?総数') then '総数'
    when 文 like '%不詳%' then '不詳'
    when 文 like '%(再掲)%' then '再掲'
    when 鍵.区間の下限(文) is not null then '区間'
    else '読めない' end;

-- 使う資料が少ない鍵は、まとめて 1 つの列に入れる。年が違っても同じ名前になるように、番号と印を外し、総数は書かない。
create macro 鍵.そのほか(組) as map_from_entries(list_sort(list_filter(list_transform(
    list_filter(map_entries(組),lambda x:x.key in('妻の年齢','夫婦のいる世帯の種類','世帯の人数','世帯員の年齢','子の数','世帯の収入の種類','働き方','就業状態','出生の月','内訳','内訳の続き')),
    lambda x:{'key':x.key,'value':case
        when x.key='妻の年齢' and 鍵.区間の種類(x.value)='総数' then '総数'
        when x.key='妻の年齢' then 鍵.区間の文(x.value)
        when x.value='夫婦のいる一般世帯' then '総数'
        when starts_with(x.key,'内訳') then x.value
        else 鍵.区分の名(x.value) end}),
    lambda x:x.value<>'総数')));

-- 見出しの 1 つずつに、共通の鍵を付ける。
create table そろえ.軸 as
with 対象 as(
    select h.資料,h.向き,h.行,h.列,h.軸,h.文字,鍵.注を外す(鍵.整える(h.文字)) 文
    from 元.見出し h join 帳簿.表の形 f on f.資料=h.資料 and cast(f.版 as integer)=h.形の版
    where h.向き<>'注記' and f.そろえる='はい'
),
-- 「子供が2人」の下に「最年少の子供が0歳」と続く表は、上の行の見出しも要る。
段 as(
    select *,case when 軸='子供の有無・数・年齢' then last_value(case when not regexp_matches(文,'^(最年少の)?子供が\d+(~\d+)?歳') then 文 end ignore nulls) over(partition by 資料,向き,軸 order by 行) end 上の見出し
    from 対象
),
-- 1 つの見出しに、2 つ以上の鍵が入っていることがある。
読み方 as(
    select t.*,unnest(case
        when t.軸='子供の有無・数・年齢' then [{'鍵':'子の数','区分':t.上の見出し},{'鍵':'年齢','区分':case when t.上の見出し=t.文 then '総数' else regexp_replace(t.文,'^(最年少の)?子供が','') end}]
        when t.軸='項目' and regexp_matches(t.文,'^\([^)]+\)世帯(数|人員)(,|$)') then [
            {'鍵':'世帯の種類','区分':regexp_extract(t.文,'^\(([^)]+)\)',1)},
            {'鍵':'数えた物','区分':case regexp_extract(t.文,'\)世帯(数|人員)',1) when '数' then '世帯' else '人' end},
            {'鍵':'世帯の人数','区分':coalesce(nullif(regexp_extract(t.文,',(.+)$',1),''),'総数')}]
        -- 年齢の並びの中に、平均や割合の列が混じる表がある。
        when regexp_matches(t.文,'^\(?(平均年齢|年齢中位数|総年齢|年齢別割合|年令別割合)') then [{'鍵':'数えた物','区分':t.文}]
        else coalesce((select list({'鍵':m.鍵,'区分':m.区分} order by m.鍵) from 鍵.見出しの読み替え m where m.軸=t.軸 and m.文字=t.文 and starts_with(t.資料,coalesce(m.資料,''))),[null]) end) 決めた
    from 段 t
)
select r.資料,r.向き,r.行,r.列,r.軸,r.文字,
    coalesce(r.決めた.鍵,a.鍵) 鍵,coalesce(a.持ち主,case when r.軸='子供の有無・数・年齢' and r.決めた.鍵='年齢' then '末の子' end) 持ち主,
    coalesce(r.決めた.区分,r.文) 文,r.決めた is not null 決めたか,
    r.文字 like '%再掲%' 再掲
from 読み方 r left join 鍵.軸の読み替え a on a.軸=r.軸;

create table そろえ.値 as
with 値 as(select v.* from 元.値 v join 帳簿.表の形 f on f.資料=v.資料 and cast(f.版 as integer)=v.形の版 where f.そろえる='はい'),
左 as(
    select 資料,行,map_from_entries(list((鍵,文) order by 鍵) filter(文<>'' and 鍵<>'使わない')) 鍵,max(持ち主) filter(鍵='年齢') 持ち主,max(持ち主) filter(鍵='所得') 所得の持ち主,bool_or(再掲) 再掲
    from そろえ.軸 where 向き='左' group by 資料,行
),
上 as(
    select 資料,列,map_from_entries(list((鍵,文) order by 鍵) filter(文<>'' and 鍵<>'使わない')) 鍵,max(持ち主) filter(鍵='年齢') 持ち主,bool_or(再掲) 再掲
    from そろえ.軸 where 向き='上' group by 資料,列
),
組 as(
    select v.資料,v.行,v.列,v.文字,map_concat(coalesce(h.鍵,map{}),coalesce(u.鍵,map{})) 鍵,coalesce(h.持ち主,u.持ち主,'本人') 持ち主,h.所得の持ち主,coalesce(h.再掲,false) or coalesce(u.再掲,false) 再掲,h.鍵['数えた物']<>u.鍵['数えた物'] 食い違い
    from 値 v left join 左 h using(資料,行) left join 上 u using(資料,列)
)
select g.資料,g.行,g.列,
    case when d.細かさ='全国' then '全国' when d.細かさ='都道府県' then '愛知県' when year(cast(d.対象の終わり as date))<2005 then '一宮市（2005年3月まで）' else '一宮市（2005年4月から）' end 地域,
    case when d.細かさ='全国' then '全国' when d.細かさ='都道府県' then '愛知県' else '一宮市' end 地域名,
    g.鍵['町の番号'] 町の番号,g.鍵['町の段'] 町の段,g.鍵['町'] 町,g.鍵['丁目'] 丁目,
    cast(d.対象の始まり as date) 対象の始まり,cast(d.対象の終わり as date) 対象の時,
    coalesce(g.鍵['数えた物'],d.数えた物) 数えた物,d.母集団,
    鍵.区分の名(coalesce(g.鍵['性'],split_part(g.鍵['性と国籍'],'｜',1),'総数')) 性,
    g.持ち主 年齢の持ち主,鍵.区間の種類(coalesce(g.鍵['年齢'],'総数')) 年齢の種類,
    鍵.区間の下限(g.鍵['年齢']) 年齢の下限,鍵.区間の上限(g.鍵['年齢']) 年齢の上限,
    鍵.区分の名(coalesce(g.鍵['配偶関係'],'総数')) 配偶関係,
    鍵.区分の名(coalesce(g.鍵['家族の種類'],'総数')) 家族の種類,
    鍵.区分の名(coalesce(g.鍵['世帯の種類'],'総数')) 世帯の種類,
    鍵.区分の名(coalesce(g.鍵['産業'],'総数')) 産業,
    鍵.区分の名(coalesce(g.鍵['学歴'],'総数')) 学歴,
    鍵.区分の名(coalesce(g.鍵['労働力状態'],'総数')) 労働力状態,
    g.所得の持ち主,鍵.区間の種類(coalesce(g.鍵['所得'],'総数')) 所得の種類,
    鍵.区間の下限(g.鍵['所得']) 所得の下限,鍵.区間の上限(g.鍵['所得']) 所得の上限,
    鍵.区分の名(coalesce(g.鍵['国籍'],split_part(g.鍵['性と国籍'],'｜',2),'国籍総数')) 国籍,
    鍵.そのほか(g.鍵) そのほかの鍵,
    g.再掲,
    case when 秘匿 or g.文字='X' then null when g.文字='-' and starts_with(d.調査,'国勢調査') then 0 else try_cast(replace(g.文字,',','') as double) end 値,
    case
        when g.文字='X' then '秘匿'
        when g.文字='-' and not starts_with(d.調査,'国勢調査') then '該当なし'
        when g.文字 in('…','...') then '不明'
        when g.文字='-' or try_cast(replace(g.文字,',','') as double) is not null then '数'
        else '読めない' end 状態
from (select *,文字='X' 秘匿 from 組) g join 帳簿.資料 d on d.資料=g.資料
-- 見出しの結合で余った空の列と、各歳の生命表の単位の文字。
-- 平均年齢の行と、割合の列のように、数えた物が食い違う所の「-」は、値ではない。
where g.文字<>'' and not(g.文字 in('年') and d.調査='生命表') and not(g.文字='-' and coalesce(g.食い違い,false))
order by 資料,行,列;

-- 1 つの区分が含む最小の単位。表の中で、より細かく分かれていない区分だけを足せば、二重にならない。
create view そろえ.長い鍵 as
unpivot (select 資料,行,列,数えた物,年齢の種類,再掲,値,状態,配偶関係,家族の種類,世帯の種類,産業,学歴,労働力状態 from そろえ.値)
on 配偶関係,家族の種類,世帯の種類,産業,学歴,労働力状態 into name 鍵の名 value 区分;

-- 使う窓口。ふだんは「元の値」を使う。
create view 使う.元の値 as
select v.* exclude(行,列),
    case d.公表の日の確かさ when '確かめた' then cast(d.公表の日 as date) when '概況の日' then cast(d.今のファイルの日 as date) end 知り得た日,
    cast(d.公表の日 as date) 公表の日,d.公表の日の確かさ,d.生まれ方,d.不詳の扱い,v.行,v.列
from そろえ.値 v join 帳簿.資料 d using(資料);

-- その日までに公表されていたと確かめた値だけを返す。公表の日が分からない物と、入れ替わったファイルの古い日は使わない。
create macro 使う.知り得た(その日) as table select * from 使う.元の値 where 知り得た日<=その日;

-- 始まりの住民を置く時だけに使う。率や流れを選ぶ時には使わない。
create macro 使う.始まりの姿(始まりの日) as table select *,知り得た日>始まりの日 後から公表 from 使う.元の値 where 対象の時<=始まりの日;

-- 選んだ人の集まりの全部の資料で比べられる、最も細かい年齢の区切り。
create macro 使う.共通の年齢の区切り(調べる地域,調べる母集団) as table
with 端 as(select distinct 資料,年齢の下限 from 使う.元の値 where 地域名=調べる地域 and 母集団=調べる母集団 and 年齢の種類='区間'),
共通 as(select 年齢の下限 from 端 group by 年齢の下限 having count(*)=(select count(distinct 資料) from 端))
select 年齢の下限 下限,lead(年齢の下限) over(order by 年齢の下限) 上限 from 共通;

-- ここから検算。足せる物（人と世帯の数）だけを調べる。見本の調査は、丸めがあるので調べない。
create table 確かめ.性の和 as
select 資料,数えた物,count(*) filter(組.総数 is not null and 組.男 is not null and 組.女 is not null) 調べた数,
    count(*) filter(組.総数<>組.男+組.女) 合わない数
from (
    select 資料,v.数えた物,max(値) filter(性='総数') 総数,max(値) filter(性='男') 男,max(値) filter(性='女') 女
    from そろえ.値 v join 帳簿.資料 d using(資料)
    where v.数えた物 in('人','世帯') and starts_with(d.調査,'国勢調査')
    group by 資料,v.数えた物,町の番号,町の段,町,丁目,年齢の種類,年齢の下限,年齢の上限,配偶関係,家族の種類,世帯の種類,産業,学歴,労働力状態,国籍,そのほかの鍵,v.再掲
) 組 group by all;

create table 確かめ.年齢の和 as
select 資料,数えた物,count(*) 調べた数,count(*) filter(総数<>和) 合わない数,bool_or(不詳か) 不詳の欄がある,count(*) filter(和>総数) 和が大きい数
from (
    select 資料,v.数えた物,max(値) filter(年齢の種類='総数') 総数,sum(値) filter(年齢の種類 in('区間','不詳')) 和,count(*) filter(年齢の種類='不詳')>0 不詳か
    from そろえ.値 v join 帳簿.資料 d using(資料)
    where v.数えた物 in('人','世帯') and starts_with(d.調査,'国勢調査') and not v.再掲
    group by 資料,v.数えた物,町の番号,町の段,町,丁目,性,配偶関係,家族の種類,世帯の種類,産業,学歴,労働力状態,国籍,そのほかの鍵
    having count(*) filter(年齢の種類='総数')=1 and count(*) filter(年齢の種類='区間')>0 and count(*) filter(値 is null)=0
) group by all;

create table 確かめ.区分の和 as
with 使った as(
    select distinct k.資料,k.鍵の名,k.区分 from そろえ.長い鍵 k join 帳簿.資料 d using(資料)
    where not k.再掲 and k.数えた物 in('人','世帯') and starts_with(d.調査,'国勢調査')
),
中身 as(select u.資料,u.鍵の名,u.区分,list(distinct m.最小単位) 単位 from 使った u join 鍵.区分の中身 m on m.鍵=u.鍵の名 and m.区分=u.区分 group by all),
-- 自分より小さい区分だけで全部を覆える区分は、分けきれている。残りは、それより細かくは分からない。
分けきれた as(
    select a.資料,a.鍵の名,a.区分 from 中身 a join 中身 b on b.資料=a.資料 and b.鍵の名=a.鍵の名 and list_has_all(a.単位,b.単位) and len(b.単位)<len(a.単位)
    group by a.資料,a.鍵の名,a.区分,a.単位 having len(list_filter(a.単位,lambda x:x<>'不詳' and not list_contains(flatten(list(b.単位)),x)))=0
),
分けきれない as(select a.* from 中身 a anti join 分けきれた using(資料,鍵の名,区分)),
-- 「農業，林業」と「うち農業」のように、一部だけが示される時は、大きい方だけを足す。
細かい as(
    select a.* from 分けきれない a where not exists(
        select 1 from 分けきれない b where b.資料=a.資料 and b.鍵の名=a.鍵の名 and list_has_all(b.単位,a.単位) and len(b.単位)>len(a.単位))
),
親子 as(
    select p.資料,p.鍵の名,p.区分 親,c.区分 子 from 中身 p join 細かい c on c.資料=p.資料 and c.鍵の名=p.鍵の名 and c.区分<>p.区分 and list_has_all(p.単位,c.単位)
),
-- 子を全部合わせると親になる組だけを調べる。「不詳」の欄だけがない表は、和が足りなければ不詳の人数と読む。
覆う as(
    select p.資料,p.鍵の名,p.区分 親,list_filter(p.単位,lambda x:not list_contains(flatten(list(c.単位)),x)) 足りない単位
    from 中身 p join 親子 e on e.資料=p.資料 and e.鍵の名=p.鍵の名 and e.親=p.区分 join 中身 c on c.資料=e.資料 and c.鍵の名=e.鍵の名 and c.区分=e.子
    group by p.資料,p.鍵の名,p.区分,p.単位
),
点 as(
    select v.資料,k.鍵の名,k.区分,v.値,
        hash(v.数えた物,v.町の番号,v.町の段,v.町,v.丁目,v.性,v.年齢の種類,v.年齢の下限,v.年齢の上限,v.国籍,v.そのほかの鍵,
            case when k.鍵の名<>'配偶関係' then v.配偶関係 end,case when k.鍵の名<>'家族の種類' then v.家族の種類 end,case when k.鍵の名<>'世帯の種類' then v.世帯の種類 end,
            case when k.鍵の名<>'産業' then v.産業 end,case when k.鍵の名<>'学歴' then v.学歴 end,case when k.鍵の名<>'労働力状態' then v.労働力状態 end) ほか
    from そろえ.値 v join そろえ.長い鍵 k using(資料,行,列) where not v.再掲 and v.数えた物 in('人','世帯')
),
和 as(
    select e.資料,e.鍵の名,e.親,p.ほか,p.値 親の値,sum(c.値) 子の和,count(*) filter(c.値 is null) 欠け
    from 親子 e join 点 p on p.資料=e.資料 and p.鍵の名=e.鍵の名 and p.区分=e.親 join 点 c on c.資料=e.資料 and c.鍵の名=e.鍵の名 and c.区分=e.子 and c.ほか=p.ほか
    group by all
)
select w.資料,w.鍵の名,w.親,o.足りない単位,count(*) 調べた数,count(*) filter(w.親の値<>w.子の和) 合わない数,count(*) filter(w.子の和>w.親の値) 和が大きい数
from 和 w join 覆う o using(資料,鍵の名,親)
where w.欠け=0 and w.親の値 is not null and (len(o.足りない単位)=0 or o.足りない単位=['不詳'])
group by all;

create view 確かめ.止まる理由 as
select format('軸「{}」の読み替えがない（{}）',軸,資料) 内容 from そろえ.軸 where 鍵 is null group by all
union all select format('{}: 読めない印が {} 欄ある',資料,count(*)) from そろえ.値 where 状態='読めない' group by 資料
union all select format('{}: 年齢か所得の見出し「{}」が読めない',資料,文字) from そろえ.軸 where 鍵 in('年齢','所得') and not 決めたか and 鍵.区間の種類(文)='読めない' group by all
union all select format('{}: 「{}」の区分「{}」が、区分の中身にない',資料,k.鍵の名,k.区分) from そろえ.長い鍵 k where not k.再掲 and not exists(select 1 from 鍵.区分の中身 m where m.鍵=k.鍵の名 and m.区分=k.区分) group by all
union all select format('{}: 元の層の版が、表の形にない',資料) from 元.見出し h where not exists(select 1 from 帳簿.表の形 f where f.資料=h.資料 and cast(f.版 as integer)=h.形の版) group by all
union all select format('{}: 同じ鍵の値が 2 つ以上ある組が {} ある',資料,count(*)) from (
    select 資料 from そろえ.値 group by 資料,数えた物,町の番号,町の段,町,丁目,性,年齢の種類,年齢の下限,年齢の上限,配偶関係,家族の種類,世帯の種類,産業,学歴,労働力状態,所得の種類,所得の下限,所得の上限,国籍,そのほかの鍵,再掲 having count(*)>1 and not bool_or(再掲)
) group by 資料
union all select format('{}: 男女の和が、総数と {} 欄で違う',資料,合わない数) from 確かめ.性の和 where 合わない数>0
union all select format('{}: 年齢の和が、総数と {} 欄で違う',資料,合わない数) from 確かめ.年齢の和 where 和が大きい数>0 or 不詳の欄がある and 合わない数>0
union all select format('{}: 「{}」の「{}」の内訳の和が、{} 欄で違う',資料,鍵の名,親,合わない数) from 確かめ.区分の和 where 和が大きい数>0 or len(足りない単位)=0 and 合わない数>0;

create view 確かめ.まとめ as
select format('そろえた値 {} 欄（{} 資料）',count(*),count(distinct 資料)) 内容 from そろえ.値
union all select format('まだそろえていない資料 {}',count(*)) from 帳簿.表の形 where そろえる<>'はい'
union all select format('男女の和を {} 組、年齢の和を {} 組、区分の和を {} 組調べ、足せるはずの所は全部合った',(select sum(調べた数) from 確かめ.性の和),(select sum(調べた数) from 確かめ.年齢の和),(select sum(調べた数) from 確かめ.区分の和))
union all select format('{}: 「{}」の和が {} 組で足りない。表に不詳の欄がないため',資料,鍵の名,合わない数) from 確かめ.区分の和 where 合わない数>0
union all select format('{}: 年齢の和が {} 組で足りない。表に不詳の欄がないため',資料,合わない数) from 確かめ.年齢の和 where 合わない数>0;
