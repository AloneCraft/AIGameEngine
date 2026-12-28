-- 1920 年から 2020 年までの国勢調査の時系列。ふつうの側だけから作る。
create table 長い年.年齢の読み替え(書き方 varchar,下限 integer,上限 integer,再掲 boolean);
insert into 長い年.年齢の読み替え values('総数',null,null,false),('15歳未満',0,15,false),('15～64歳',15,65,false),('65歳以上',65,null,false),('（再掲）15歳未満',0,15,true),('（再掲）15～64歳',15,65,true),('（再掲）65歳以上',65,null,true),('80歳以上',80,null,false),('85歳以上',85,null,false),('80～84歳（80歳以上）',80,85,false),('70～74歳（70歳以上）',70,75,false);
insert into 長い年.年齢の読み替え select 齢||'～'||(齢+4)||'歳',齢,齢+5,false from range(0,85,5) t(齢);

-- 原本の中で、男女の和と総数が合わない所。元の値は直さず、印だけを付ける。
-- 1925 年の広島県の、80 歳以上の女は 4,534 と書いてあるが、男女の総数と、女の総数から逆算すると、どちらも 4,584 になる。
create table 長い年.食い違い(年 integer,地域コード varchar,年齢 varchar);
insert into 長い年.食い違い values(1925,'34000','80～84歳（80歳以上）'),(1925,'34000','（再掲）65歳以上');

-- 表の注にある 3 つの違い。
-- 80 歳から上を 1 つにまとめた年と、沖縄県だけ 70 歳から上を 1 つにまとめた年は、上限を外す。
-- 1945 年は数え年なので、下限と上限を 1 つ上げ、満年齢の値と混ぜないように印を付ける。
create table 長い年.値 as
select v.資料,v.年,v.扱い 値の扱い,v.地域コード,v.地域名,
    case when v.地域コード='00000' then '全国' when v.地域コード like '%000' then '都道府県' when substr(v.地域コード,3,1)='1' and v.地域名 like '%区' then '区' when substr(v.地域コード,3,1)='1' and v.地域名 like '%区部' then '特別区部' when substr(v.地域コード,3,1)='1' then '政令指定都市' else '市町村' end 段,
    v.性,case when v.年=1945 then '数え年' else '満年齢' end 年齢の数え方,
    case when v.年=1945 and a.下限>0 then a.下限+1 when v.年=1945 and a.下限=0 then 1 else a.下限 end 年齢の下限,
    case when v.年齢='80～84歳（80歳以上）' and (v.年 in(1920,1930,1935) or v.年=1950 and v.地域コード<>'47000') then null when v.年齢='70～74歳（70歳以上）' and v.年 in(1950,1955) then null when v.年=1945 then a.上限+1 else a.上限 end 年齢の上限,
    coalesce(a.再掲,false) 再掲,nullif(v.配偶関係,'') 配偶関係,
    case when v.文字='-' then 0 else try_cast(v.文字 as bigint) end 値,v.文字,a.書き方 is null 読めない年齢,
    exists(select 1 from 長い年.食い違い f where f.年=v.年 and f.地域コード=v.地域コード and f.年齢=v.年齢) 原本の食い違い
from 元の長い年 v left join 長い年.年齢の読み替え a on a.書き方=v.年齢
order by v.資料,v.年,v.地域コード;

create view 長い年.使う as select * exclude(文字,読めない年齢),地域コード='23000' 隠した市がある from 長い年.値;

-- 昔の市町村の値を、2020 年 10 月 1 日の市町村にまとめ直した物。足し算だけなので、推定ではない。
-- 2 つ以上に分かれた町村があると足し算では出せない。その行き先の市町村には、欠けがある印を付ける。
-- 政令指定都市の区に入った町は、その市にまとめる。
create view 地域.市にまとめる as
select g.コード,coalesce(市.コード,g.コード) 市のコード from 地域.市区町村 g left join 地域.市区町村 市 on g.段='区' and 市.段='政令指定都市' and 市.県のコード=g.県のコード and starts_with(g.名前,市.名前);

create view 長い年.今の市町村 as
select v.年,v.値の扱い,g.コード 地域コード,g.名前 地域名,v.性,v.年齢の数え方,v.年齢の下限,v.年齢の上限,sum(v.値) filter(not k.分かれた) 値,count(distinct v.地域コード) 元の市町村の数,bool_or(k.分かれた) 欠けがある
from 長い年.値 v join 地域.今へ k on k.年=v.年 and k.コード=v.地域コード join 地域.市にまとめる m on m.コード=k.今のコード join 地域.市区町村 g on g.コード=m.市のコード
where v.段 in('市町村','政令指定都市','特別区部') and v.資料 like '%年齢3区分%'
group by v.年,v.値の扱い,g.コード,g.名前,v.性,v.年齢の数え方,v.年齢の下限,v.年齢の上限;

-- 紙の表から読んだ、1950 年から 1975 年までの人口。1960 年までは、確かめられない市町村を抜いてある。抜けた町村の行き先には、欠けがある印を付ける。
create view 長い年.紙の今の市町村 as
with 段 as(from 長い年.紙の表 where 使う),
町村 as(select y.年,c.地域コード from (select distinct 年,区域の年 from 段) y join (select distinct 区域の年,地域コード from 段 where not 区か) c using(区域の年) where not(c.地域コード='13421' and y.年<1968))
select t.年,g.コード 地域コード,g.名前 地域名,sum(v.値) filter(not k.分かれた) 値,count(distinct t.地域コード) 元の市町村の数,bool_or(k.分かれた or v.値 is null) 欠けがある,coalesce(bool_or(v.読み方 in('境界の変更を比で直した','並び順で決めた')),false) 推定を含む
from 町村 t left join 段 v on v.年=t.年 and v.地域コード=t.地域コード join 地域.今へ k on k.年=(select max(年) from 段 where 区域の年=(select any_value(区域の年) from 段 where 年=t.年)) and k.コード=t.地域コード join 地域.市にまとめる m on m.コード=k.今のコード join 地域.市区町村 g on g.コード=m.市のコード
group by t.年,g.コード,g.名前;

create view 長い年.止まる理由 as
select 資料||': 読めない年齢がある' 内容 from 長い年.値 where 読めない年齢 group by 資料
union all select 資料||': 読めない値がある' from 長い年.値 where 値 is null group by 資料
union all select 資料||': 同じ鍵の値が 2 つ以上ある' from (select 資料 from 長い年.値 group by 資料,年,値の扱い,地域コード,性,年齢の下限,年齢の上限,再掲,配偶関係 having count(*)>1) group by 資料
union all select 資料||'、'||年||' 年: 男女の和が総数と違う所が '||count(*)||' ある' from (select 資料,年,sum(値) filter(性='総数') 総,sum(値) filter(性<>'総数') 和 from 長い年.値 where 地域コード<>'00000' and not 原本の食い違い group by 資料,年,値の扱い,地域コード,年齢の下限,年齢の上限,再掲,配偶関係) where 総<>和 group by 資料,年
union all select 資料||'、'||年||' 年: 年齢の和が総数より多い所が '||count(*)||' ある' from (select 資料,年,sum(値) filter(年齢の下限 is null) 総,sum(値) filter(年齢の下限 is not null and not 再掲) 和 from 長い年.値 group by 資料,年,値の扱い,地域コード,性,配偶関係) where 和>総 group by 資料,年
union all select 資料||'、'||年||' 年: 不詳を補ったのに、年齢の和が総数と違う所が '||count(*)||' ある' from (select 資料,年,sum(値) filter(年齢の下限 is null) 総,sum(値) filter(年齢の下限 is not null and not 再掲) 和 from 長い年.値 where 値の扱い='公式に不詳を補った値' group by 資料,年,地域コード,性,配偶関係) where 和<>総 group by 資料,年
union all select '2020 年の人口が、別の表と違う市区町村が '||count(*)||' ある' from (select v.値 甲,u.値 乙 from 長い年.値 v join main.使う u on u.地域コード=v.地域コード and u.性=v.性 and u.年齢の種類='総数' and u.数えた物='人' and u.国籍='国籍総数' and u.資料='国勢調査2020_人口_年齢各歳' where v.年=2020 and v.年齢の下限 is null and v.配偶関係 is null and v.段<>'全国' and v.資料 like '%3区分%') where 甲<>乙 having count(*)>0
union all select '3 区分の表と 5 歳ごとの表で、県の値が違う所が '||count(*)||' ある' from (select a.値 甲,b.値 乙 from 長い年.値 a join 長い年.値 b on a.年=b.年 and a.値の扱い=b.値の扱い and a.地域コード=b.地域コード and a.性=b.性 and a.年齢の下限 is not distinct from b.年齢の下限 and a.年齢の上限 is not distinct from b.年齢の上限 where a.資料 like '%3区分%' and a.段='都道府県' and b.資料='国勢調査1920から2020_年齢5歳_県' and (b.再掲 or b.年齢の下限 is null)) where 甲<>乙 having count(*)>0
union all select 年||' 年の '||count(*)||' の市町村が、2020 年のどの市町村になったか分からない: '||string_agg(名,'、' order by 名) from (select distinct 年,地域コード||地域名 名 from 長い年.値 v where 段 in('市町村','政令指定都市','特別区部') and not exists(select 1 from 地域.今へ k join 地域.市区町村 g on g.コード=k.今のコード where k.年=v.年 and k.コード=v.地域コード)) group by 年
union all select 年||' 年: 2020 年の市町村にまとめ直すと、数が '||count(distinct 地域コード)||' になり、2020 年の数と違う' from 長い年.今の市町村 group by 年 having count(distinct 地域コード)<>(select count(*) from 地域.市区町村 where 段 in('市町村','政令指定都市','特別区部'))
union all select '紙の表: 同じ鍵の値が 2 つ以上ある' where exists(select 1 from 長い年.紙の表 group by 使う,年,地域コード having count(*)>1)
union all select '紙の表: 読めない値がある' where exists(select 1 from 長い年.紙の表 where 値 is null or 値<0)
union all select '紙の表、'||年||' 年の '||count(*)||' の市町村が、2020 年のどの市町村になったか分からない: '||string_agg(地域コード,'、' order by 地域コード) from (select distinct 年,地域コード from 長い年.紙の表 v where 使う and not 区か and not exists(select 1 from 地域.今へ k join 地域.市区町村 g on g.コード=k.今のコード where k.年=v.年 and k.コード=v.地域コード)) group by 年;
