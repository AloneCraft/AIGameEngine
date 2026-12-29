-- どの市、どの年でも答えるための材料。元の値の表は書き換えず、ここへ写して使う。
create schema 必ず;
create view 必ず.市の名簿 as select コード 地域コード,県のコード 県,名前 地域名 from 地域.市区町村 where 段 in('市町村','政令指定都市','特別区部');

-- 昔の市町村と、2020 年の市町村のつながり。区は市にまとめる。
create table 必ず.つながり as
select distinct k.年,k.コード 昔のコード,m.市のコード 地域コード from 地域.今へ k join 地域.市にまとめる m on m.コード=k.今のコード;
-- 1965 年までの紙の表は、1970 年の境界で並んでいる。その年の値が読めなかった町も、1970 年の番号でつなぐ。
delete from 必ず.つながり where 年<1970;
insert into 必ず.つながり select y.年,k.昔のコード,k.地域コード from 必ず.つながり k,(values(1950),(1955),(1960),(1965)) y(年) where k.年=1970;

create table 必ず.県の人口の材料 as
select 地域コード,年,値 from 長い年.値 where 資料='国勢調査1920から2020_年齢5歳_県' and 段='都道府県' and 値の扱い='数えた値' and 性='総数' and 年齢の下限 is null and 配偶関係 is null;

-- 奄美群島は 1953 年に日本へ戻ったので、1950 年の鹿児島県の国勢調査の人口には入っていない。町の値だけがある。
create macro 必ず.県の外か(コード,年) as 年=1950 and (コード='46207' or コード between '46521' and '46539');

-- 1980 年からは市区町村の表、1950 年から 1975 年までは紙の表。1965 年より前の紙の表は、抜けた町も行として残し、値を空にする。
create table 必ず.市の人口の材料 as
with 昔の値 as(
    select 年,地域コード 昔のコード,値,false 推定か from 長い年.値 where 資料 like '%年齢3区分%' and 値の扱い='数えた値' and 段 in('市町村','政令指定都市','特別区部') and 性='総数' and 年齢の下限 is null and 配偶関係 is null
    union all
    select t.年,t.地域コード,v.値,coalesce(v.読み方 in('境界の変更を比で直した','並び順で決めた'),false)
    from (select y.年,c.地域コード from (select distinct 年,区域の年 from 長い年.紙の表 where 使う) y join (select distinct 区域の年,地域コード from 長い年.紙の表 where 使う and not 区か) c using(区域の年) where not(c.地域コード='13421' and y.年<1968)) t
        left join 長い年.紙の表 v on v.使う and v.年=t.年 and v.地域コード=t.地域コード),
つなぐ as(select v.*,k.地域コード,count(*) over(partition by v.年,v.昔のコード) 行き先の数 from 昔の値 v join 必ず.つながり k on k.年=v.年 and k.昔のコード=v.昔のコード)
select v.年,v.地域コード,n.県,v.昔のコード,v.値,v.行き先の数,v.推定か,必ず.県の外か(v.昔のコード,v.年) 県の外か from つなぐ v join 必ず.市の名簿 n using(地域コード);

-- 男女と年齢 3 区分。年齢の分からない人は、同じ性の中で、分かっている人と同じ割合に分ける。
create table 必ず.中身の数えた値 as
with 生 as(
    select 年,地域コード,地域コード 昔のコード,1 行き先の数,性,年齢の下限 下限,値 from 長い年.値 where 資料='国勢調査1920から2020_年齢5歳_県' and 段='都道府県' and 値の扱い='数えた値' and 性<>'総数' and 配偶関係 is null and 年<>1945 and (年齢の下限 is null or 再掲)
    union all
    select v.年,k.地域コード,v.地域コード,count(*) over(partition by v.年,v.地域コード,v.性,v.年齢の下限),v.性,v.年齢の下限,v.値 from 長い年.値 v join 必ず.つながり k on k.年=v.年 and k.昔のコード=v.地域コード where v.資料 like '%年齢3区分%' and v.値の扱い='数えた値' and v.段 in('市町村','政令指定都市','特別区部') and v.性<>'総数' and v.配偶関係 is null)
select 地域コード,年,性,case 下限 when 0 then 0 when 15 then 1 when 65 then 2 end 区分,sum(値/行き先の数)::double 値 from 生 group by all;

create table 必ず.不詳 as
select 地域コード,年,性,sum(値) filter(区分 is null)-coalesce(sum(値) filter(区分 is not null),0) 人 from 必ず.中身の数えた値 group by all;

create view 必ず.中身の材料 as
select v.地域コード,v.年,v.性,v.区分,case when w.和>0 then v.値*t.値/w.和 else 0 end 値
from 必ず.中身の数えた値 v join 必ず.中身の数えた値 t on t.地域コード=v.地域コード and t.年=v.年 and t.性=v.性 and t.区分 is null
    join (select 地域コード,年,性,sum(値) 和 from 必ず.中身の数えた値 where 区分 is not null group by all) w on w.地域コード=v.地域コード and w.年=v.年 and w.性=v.性
where v.区分 is not null;

-- 国連の表から、日本の男女と年齢 3 区分。2020 年と、その先の 5 年ごと。
create table 必ず.国の年齢 as
select 国,年,性,case when 年齢の下限<15 then 0 when 年齢の下限<65 then 1 else 2 end 区分,sum(文字::double*倍) 値 from 元の世界 where 資料='国連_世界人口推計2024_年齢5歳' and 性<>'総数' group by all;
create view 必ず.国連の日本 as select 年,性,区分,値 from 必ず.国の年齢 where 国='JPN' and 年>=2020 and 年%5=0;

create table 必ず.節の印(地域コード varchar,年 integer,値 double,段 varchar,方法 varchar,離れ integer,当時の市 double);
create table 必ず.節の中身(地域コード varchar,年 integer,性 varchar,区分 integer,値 double);
create table 必ず.試し(種類 varchar,問い varchar,基の年 integer,離れ integer,地域コード varchar,規模 double,比 double);
create table 必ず.国の復元 as
select w.国,case when w.資料 like '国連%' then '国連' when w.資料 like 'マディソン%' then 'マディソン' else '統計年鑑' end 資料,w.年,w.文字::double*w.倍 値 from 元の世界 w
where w.項目='人口' and w.性='総数' and w.年齢の下限 is null and w.資料 not like 'クリオ%' and w.文字::double>0
union all
select b.国,'クリオ',w.年,w.文字::double*w.倍 from 元の世界 w join 国の番号 b on b.番号=w.国 where w.資料 like 'クリオ%' and w.文字::double>0;
create table 必ず.国の昔(国 varchar,年 integer,値 double,下 double,上 double,段 varchar,方法 varchar,離れ integer);
