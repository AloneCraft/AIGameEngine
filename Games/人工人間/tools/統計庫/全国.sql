-- 2020 年の国勢調査の、全国の市区町村の表。ふつうの側だけから作る。封印した地域の行は、ここに来ない。
-- 見出しの意味（性、年齢、産業など）は、一宮市で確かめた「そろえる層」の物を、同じ見出しの欄にそのまま使う。
create schema 地域;
create table 地域.市区町村 as
with 名 as(select 地域コード コード,min(地域名) 名前,count(distinct 地域名) 名の数 from 元 where 資料='国勢調査2020_年齢と配偶関係' group by 地域コード)
select コード,名前,substr(コード,1,2)||'000' 県のコード,
    case when コード='00000' then '全国' when コード like '%000' then '都道府県' when substr(コード,3,1)='1' and 名前 like '%区' then '区' when substr(コード,3,1)='1' and 名前 like '%区部' then '特別区部' when substr(コード,3,1)='1' then '政令指定都市' else '市町村' end 段
from 名;

create table 鍵 as
with 左 as(select 資料,行,string_agg(文字,'|' order by 軸) 鍵 from 一宮.元.見出し where 向き='左' and 軸<>'地域名' group by 資料,行)
select row_number() over(order by v.資料,v.行,v.列) 番号,左.鍵 元の鍵,v.* exclude(地域,地域名,町の番号,町の段,町,丁目,値,状態)
from 一宮.そろえ.値 v join 左 using(資料,行) where 資料 in(select distinct 資料 from 元);

create table 値 as
select e.資料,e.地域コード,k.番号 鍵の番号,
    case when e.文字='X' then null when e.文字='-' then 0 else try_cast(replace(e.文字,',','') as double) end 値,
    case when e.文字='X' then '秘匿' when e.文字 in('…','...') then '不明' when e.文字='-' or try_cast(replace(e.文字,',','') as double) is not null then '数' else '読めない' end 状態
from 元 e left join 鍵 k on k.資料=e.資料 and k.元の鍵=e.鍵 and k.列=e.列
where e.文字<>''
order by e.資料,k.番号,e.地域コード;

-- 県の合計から、ほかの市町村を引くと、封印した市の値が分かる。隠した市のある県に、印を付ける。
create view 使う as
select v.資料,g.コード 地域コード,g.名前 地域名,g.段,g.県のコード,g.コード='23000' 隠した市がある,k.* exclude(番号,元の鍵,資料,行,列),v.値,v.状態
from 値 v join 地域.市区町村 g on g.コード=v.地域コード join 鍵 k on k.番号=v.鍵の番号;

create view 止まる理由 as
select 資料||': 一宮市にない見出しの欄が '||count(*)||' ある' 内容 from 値 where 鍵の番号 is null group by 資料
union all select 資料||': 読めない値が '||count(*)||' ある' from 値 where 状態='読めない' group by 資料
union all select 資料||': 同じ地域の同じ鍵の値が 2 つ以上ある' from (select 資料 from 値 group by 資料,地域コード,鍵の番号 having count(*)>1) group by 資料
union all select 資料||': 地域の数が '||count(distinct 地域コード)||' で、ほかの表と違う' from 値 group by 資料 having count(distinct 地域コード)<>(select count(*) from 地域.市区町村)
union all select v.資料||': 一宮市の値が、一宮市のデータベースと違う' from 値 v join 鍵 k on k.番号=v.鍵の番号 join 一宮.そろえ.値 i on i.資料=k.資料 and i.行=k.行 and i.列=k.列 where not exists(from 訂正.一覧 t where t.資料=v.資料 and t.地域コード='23203') and v.地域コード='23203' and v.値 is distinct from i.値 group by v.資料
union all select '封印した地域が、ふつうの側にある' from 地域.市区町村 where コード='23206' or 名前 like '%春日井%';
