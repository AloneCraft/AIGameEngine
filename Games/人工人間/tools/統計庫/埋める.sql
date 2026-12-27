-- 計算した値、埋めた値、2020 年の形に写し直した欄を作る。元の値は変えない。作る.sql の後に動かす。

create macro 鍵.帯(種類,下限,上限) as case when 種類 in('区間','再掲') then format('{}~{}',下限,coalesce(cast(上限 as varchar),'')) else 種類 end;

-- 足し算と引き算だけで決まる値。推定ではないが、元の表には書かれていない。
create table そろえ.計算した値 as
select v.* replace('不詳' as 家族の種類,v.値-w.和 as 値,null as 列),'総数から内訳を引いた' 作り方
from そろえ.値 v join (
    select 資料,行,数えた物,そのほかの鍵,sum(値) 和 from そろえ.値 where 家族の種類 in('親族のみの世帯','非親族を含む世帯','単独世帯') group by all having count(値)=3
) w using(資料,行,数えた物,そのほかの鍵)
where v.家族の種類='総数' and v.数えた物 in('人','世帯') and v.資料 in('国勢調査2010_世帯の人数と家族の種類','国勢調査2010_世帯主と家族の種類','国勢調査2010_町と家族の種類')
union all by name
select v.* replace('不詳' as 学歴,v.値-w.和 as 値,null as 列),'総数から内訳を引いた' 作り方
from そろえ.値 v join (select 資料,行,sum(値) 和 from そろえ.値 where 学歴 in('卒業者','在学者','未就学者') group by all having count(値)=3) w using(資料,行)
where v.学歴='総数' and v.資料='国勢調査2010_年齢と学歴'
union all by name
-- 65 歳以上だけの世帯で、1 人の世帯は、65 歳以上の単独世帯である。子供のいる世帯には、1 つもない。
select v.* replace('65歳以上の単独世帯' as 家族の種類,true as 再掲,null as 列,相手.鍵 as そのほかの鍵,case when 相手.居るか then v.値 else 0 end as 値),'言葉の意味から決まる' 作り方
from そろえ.値 v cross join (values
    (map{}::map(varchar,varchar),true),(map{'世帯員の年齢':'65歳以上世帯員のいる一般世帯'},true),(map{'世帯員の年齢':'65歳以上世帯員のみの一般世帯'},true),
    (map{'世帯員の年齢':'6歳未満世帯員のいる一般世帯'},false),(map{'世帯員の年齢':'18歳未満世帯員のいる一般世帯'},false)) 相手(鍵,居るか)
where v.資料='国勢調査2010_町と家族の種類' and v.家族の種類='単独世帯' and v.数えた物='世帯' and v.そのほかの鍵['世帯員の年齢']='65歳以上世帯員のみの一般世帯';

-- 「子供あり」だけは末の子の年齢が 1 歳ごとなので、子供の数ごとの行と同じ区切りに足す。
insert into そろえ.計算した値 by name
select v.* exclude(行,列,年齢の下限,年齢の上限,値),min(v.行) 行,b.下限 年齢の下限,b.上限 年齢の上限,sum(v.値) 値,'細かい年齢を足した' 作り方
from そろえ.値 v cross join (select unnest([1,3,6,9,12,15]) 下限,unnest([3,6,9,12,15,18]) 上限) b
where v.資料='国勢調査2010_夫婦の子の数と末の子' and v.そのほかの鍵['子の数']='子供あり' and v.年齢の種類='区間' and v.年齢の下限>=b.下限 and v.年齢の上限<=b.上限 group by all;

create temp table 四人まで as
select 資料,sum(値*cast(regexp_extract(そのほかの鍵['世帯の人数'],'(\d)人$',1) as integer)) 人 from そろえ.値
where 資料='国勢調査2010_世帯の種類と人数' and 世帯の種類='一般世帯' and 数えた物='世帯' and regexp_matches(そのほかの鍵['世帯の人数'],'^世帯人員が[1-4]人$') group by 資料;
insert into そろえ.計算した値 by name
select v.* replace(map{'世帯の人数':'世帯人員が1~4人'} as そのほかの鍵,t.人 as 値,null as 列),'世帯の数に人数を掛けて足した' 作り方
from そろえ.値 v join 四人まで t using(資料) where v.世帯の種類='一般世帯' and v.数えた物='人';
insert into そろえ.計算した値 by name
select v.* replace('総数' as 世帯の種類,v.値+t.人 as 値,null as 列),'一般世帯と施設等の世帯を足した' 作り方
from そろえ.値 v join 四人まで t using(資料) where v.世帯の種類='施設等の世帯' and v.数えた物='人' and v.そのほかの鍵['世帯の人数']='世帯人員が1~4人';

-- 65 歳以上の単独世帯は、世帯主の年齢ごとの単独世帯を足すと決まる。前の CSV は 0 だったので、写し方の版 2 だけで使う。
create temp table 高齢の単独 as
select v.行,coalesce(sum(f.値),0) 値 from そろえ.値 v left join そろえ.値 f on f.資料=v.資料 and f.性=v.性 and f.数えた物='世帯' and f.家族の種類='単独世帯' and f.年齢の種類='区間' and not f.再掲 and f.年齢の下限>=65
    and (v.年齢の種類='総数' or f.年齢の下限>=v.年齢の下限 and coalesce(f.年齢の上限,9999)<=coalesce(v.年齢の上限,9999))
where v.資料='国勢調査2010_世帯主と家族の種類' and v.数えた物='世帯' and v.家族の種類='単独世帯' and v.年齢の種類<>'不詳' group by v.行;
insert into そろえ.計算した値 by name
select v.* replace('65歳以上の単独世帯' as 家族の種類,true as 再掲,null as 列,s.値 as 値),'単独世帯を世帯主の年齢で数えた' 作り方
from そろえ.値 v join 高齢の単独 s using(行) where v.資料='国勢調査2010_世帯主と家族の種類' and v.数えた物='世帯' and v.家族の種類='単独世帯'
union all by name
select v.* replace('65歳以上の単独世帯' as 家族の種類,true as 再掲,null as 列,case when coalesce(v.そのほかの鍵['世帯の人数'],'') in('','世帯人員が1人') then t.値 else 0 end as 値),'単独世帯を世帯主の年齢で数えた' 作り方
from そろえ.値 v cross join (select s.値 from 高齢の単独 s join そろえ.値 h using(行) where h.資料='国勢調査2010_世帯主と家族の種類' and h.数えた物='世帯' and h.家族の種類='単独世帯' and h.性='総数' and h.年齢の種類='総数') t
where v.資料='国勢調査2010_世帯の人数と家族の種類' and v.数えた物='世帯' and v.家族の種類='単独世帯';

-- 元の値と計算した値。ここから先の材料にする。
create view 埋め.もと as
select * from (from そろえ.値 union all by name select * exclude(作り方) from そろえ.計算した値) where 状態='数' and 値 is not null;

-- 推定した値。幅、方法、知り得た日のどれかが欠けたら、「作る」が止まる。
create table 埋め.値 as select *,''::varchar 方法,0::integer 版,0.0::double 低い側,0.0::double 高い側,date '1900-01-01' 知り得た日,''::varchar 代わりをする欄 from そろえ.値 where false;

create temp table 知った日 as select 資料,case 公表の日の確かさ when '確かめた' then cast(公表の日 as date) when '概況の日' then cast(今のファイルの日 as date) end 日 from 帳簿.資料;

-- 2010 年の表には「15～64歳」と「20～69歳」がないので、先に足す。割り振りは、足した後の欄ごとに行う。
create temp table 配偶の欄 as
select * from そろえ.値 where 資料='国勢調査2010_年齢と配偶関係' and 国籍='国籍総数' and 数えた物='人';
insert into そろえ.計算した値 by name
select * exclude(元の下限,元の上限),'細かい年齢を足した' 作り方 from (
    select any_value(v.資料) 資料,min(v.行) 行,v.* exclude(資料,行,列,年齢の種類,年齢の下限,年齢の上限,値,再掲),'再掲' 年齢の種類,b.下限 年齢の下限,b.上限 年齢の上限,sum(v.値) 値,true 再掲,b.下限 元の下限,b.上限 元の上限
    from 配偶の欄 v cross join (values(15,65),(20,70)) b(下限,上限) where v.年齢の種類='区間' and not v.再掲 and v.年齢の下限>=b.下限 and v.年齢の上限<=b.上限 group by all
);
insert into 配偶の欄 by name select * exclude(作り方) from そろえ.計算した値 where 資料='国勢調査2010_年齢と配偶関係';
insert into 埋め.値 by name
select v.* replace(round(v.値*t.値/w.和,4) as 値,null as 列),'同じ表の割合で割り振る' 方法,1 版,v.値 低い側,v.値+t.値-w.和 高い側,d.日 知り得た日,'同じ性と年齢の、不詳を除いた数' 代わりをする欄
from 配偶の欄 v
join 配偶の欄 t on t.性=v.性 and t.配偶関係='総数' and 鍵.帯(t.年齢の種類,t.年齢の下限,t.年齢の上限)=鍵.帯(v.年齢の種類,v.年齢の下限,v.年齢の上限)
join (select 性,鍵.帯(年齢の種類,年齢の下限,年齢の上限) 帯,sum(値) 和 from 配偶の欄 where 配偶関係 in('未婚','有配偶','死別','離別') group by all) w on w.性=v.性 and w.帯=鍵.帯(v.年齢の種類,v.年齢の下限,v.年齢の上限)
join 知った日 d on d.資料=v.資料
where v.配偶関係<>'総数' and w.和>0;
-- 版 2 は、割り振るのを男女と細かい年齢だけにし、男女の総数と広い年齢は、割り振った物を足す。
insert into 埋め.値 by name
with 前 as(select * from 埋め.値 where 方法='同じ表の割合で割り振る' and 版=1)
select any_value(columns(t.* exclude(値,低い側,高い側,版))),2 版,sum(f.値) 値,sum(f.低い側) 低い側,sum(f.高い側) 高い側
from 前 t join 前 f on f.性<>'総数' and f.年齢の種類='区間' and not f.再掲 and f.配偶関係=t.配偶関係 and (t.性='総数' or f.性=t.性)
    and (t.年齢の種類='総数' or f.年齢の下限>=t.年齢の下限 and coalesce(f.年齢の上限,9999)<=coalesce(t.年齢の上限,9999))
group by t.性,t.配偶関係,t.年齢の種類,t.年齢の下限,t.年齢の上限,t.再掲;

-- 85 歳以上を 3 つに分ける。
create temp table 高齢の人口 as
select 性,sum(値) filter(年齢の下限>=75 and 年齢の上限<=80) 七十五,sum(値) filter(年齢の下限>=80 and 年齢の上限<=85) 八十,
    sum(値) filter(年齢の下限>=85 and 年齢の上限<=90) 八十五,sum(値) filter(年齢の下限>=90 and 年齢の上限<=95) 九十,sum(値) filter(年齢の下限>=95) 九十五
from そろえ.値 where 資料='国勢調査2010_人口_年齢各歳' and 国籍='国籍総数' and 数えた物='人' and 年齢の種類='区間' and not 再掲 group by 性;
create temp table 分ける材料 as
select v.*,p.* exclude(性),y.日 日
from 埋め.もと v join 高齢の人口 p using(性) cross join (select max(日) 日 from 知った日 where 資料 in('国勢調査2010_人口_年齢各歳','国勢調査2010_年齢と産業','国勢調査2010_年齢と学歴')) y
where v.資料 in('国勢調査2010_年齢と産業','国勢調査2010_年齢と学歴') and v.数えた物='人' and v.年齢の種類='区間' and v.年齢の下限=85;
insert into 埋め.値 by name
select m.* exclude(七十五,八十,八十五,九十,九十五,日) replace(b.下限 as 年齢の下限,b.上限 as 年齢の上限,m.値*b.人/(八十五+九十+九十五) as 値,null as 列),'人口の割合で分ける' 方法,1 版,0 低い側,m.値 高い側,m.日 知り得た日,'85歳以上' 代わりをする欄
from 分ける材料 m,lateral (values(85,90,m.八十五),(90,95,m.九十),(95,null,m.九十五)) b(下限,上限,人);
-- 版 2 は、男女を分けた後に足して、総数とする。
insert into 埋め.値 by name
with 前 as(select * from 埋め.値 where 方法='人口の割合で分ける' and 版=1 and 資料='国勢調査2010_年齢と学歴')
select any_value(columns(t.* exclude(値,版))),2 版,sum(f.値) 値 from 前 t join 前 f on f.性<>'総数' and (t.性='総数' or f.性=t.性) and f.学歴=t.学歴 and f.年齢の下限=t.年齢の下限 and f.そのほかの鍵=t.そのほかの鍵
group by t.性,t.学歴,t.年齢の下限,t.そのほかの鍵;
-- 2010 年の表は大学と大学院を分けていない。2010 年より前に公表された、2007 年の県の割合で分ける。
-- 県の表は見本の調査で、大学院の人が少ない年齢は大きく揺れる。35 歳からは 10 歳ごと、65 歳からは 1 つにまとめる。
create temp table 県の大学院 as
select v.性,b.下限,b.上限,coalesce(sum(v.値) filter(v.学歴='大学院'),0)/sum(v.値) 割合
from そろえ.値 v join (values(20,25),(25,30),(30,35),(35,45),(45,55),(55,65),(65,null)) b(下限,上限) on v.年齢の下限>=b.下限 and (b.上限 is null or v.年齢の上限<=b.上限)
where v.資料='就業構造基本調査2007_年齢と教育_愛知県' and v.学歴 in('大学','大学院') and v.性<>'総数' and v.年齢の種類='区間' and cardinality(v.そのほかの鍵)=0 group by all;
create temp table 大学を分けた as
with もと as(
    select 資料,性,年齢の種類,年齢の下限,年齢の上限,値 from そろえ.値 where 資料='国勢調査2010_年齢と学歴' and 学歴='大学・大学院' and 性<>'総数' and 年齢の種類='区間'
    union all select 資料,性,年齢の種類,年齢の下限,年齢の上限,値 from 埋め.値 where 方法='人口の割合で分ける' and 版=2 and 学歴='大学・大学院' and 性<>'総数'
),
-- 県の表に大学を出た人が 1 人もいない年齢は、分ける人がいない時だけ、分けなくてよい。
分けた as(
    select m.*,case when m.値=0 then 0 else k.割合 end*m.値 院 from もと m left join 県の大学院 k on k.性=m.性 and m.年齢の下限>=k.下限 and (k.上限 is null or m.年齢の下限<k.上限)
)
-- 総数の年齢には、85 歳以上の 1 つだけを足す。3 つに分けた物も足すと、二重になる。
select 性,年齢の種類,年齢の下限,年齢の上限,院,値 from 分けた
union all by name select 性,'総数' 年齢の種類,null 年齢の下限,null 年齢の上限,sum(院) 院,sum(値) 値 from 分けた where 年齢の下限<85 or 年齢の下限=85 and 年齢の上限 is null group by 性;
insert into 埋め.値 by name
with 全部 as(
    from 大学を分けた union all by name select '総数' 性,年齢の種類,年齢の下限,年齢の上限,case when count(院)=2 then sum(院) end 院,sum(値) 値 from 大学を分けた group by 年齢の種類,年齢の下限,年齢の上限
),
見本 as(select * from そろえ.値 where 資料='国勢調査2010_年齢と学歴' and 学歴='大学・大学院' and 性='総数' and 年齢の種類='総数')
select v.* replace(a.性 as 性,a.年齢の種類 as 年齢の種類,a.年齢の下限 as 年齢の下限,a.年齢の上限 as 年齢の上限,x.学歴 as 学歴,case x.学歴 when '大学院' then a.院 else a.値-a.院 end as 値,null as 行,null as 列),
    '県の割合で大学院を分ける' 方法,1 版,0 低い側,a.値 高い側,(select max(日) from 知った日 where 資料 in('国勢調査2010_年齢と学歴','国勢調査2010_人口_年齢各歳','就業構造基本調査2007_年齢と教育_愛知県')) 知り得た日,'大学・大学院' 代わりをする欄
from 全部 a cross join 見本 v cross join (values('大学'),('大学院')) x(学歴);
create temp table 率で分けた as
with 前 as(
    select v.資料,v.行,v.性,v.産業,v.そのほかの鍵,v.年齢の下限,v.値 from 埋め.もと v where v.資料='国勢調査2010_年齢と産業' and v.数えた物='人' and v.年齢の下限 in(75,80) and v.年齢の種類='区間' and not v.再掲
),
率 as(
    select m.*,a.値/m.七十五 一,b.値/m.八十 二 from 分ける材料 m
    join 前 a on a.性=m.性 and a.産業=m.産業 and a.そのほかの鍵=m.そのほかの鍵 and a.年齢の下限=75
    join 前 b on b.性=m.性 and b.産業=m.産業 and b.そのほかの鍵=m.そのほかの鍵 and b.年齢の下限=80
    where m.性<>'総数' and m.資料='国勢調査2010_年齢と産業'
),
重み as(select r.*,case when 一>0 then least(1,二/一) else 0 end 比 from 率 r),
分けた as(
    select w.* exclude(七十五,八十,八十五,九十,九十五,一,二,比) replace(b.下限 as 年齢の下限,b.上限 as 年齢の上限,null as 列,
        -- 延ばした率が 0 になる産業は、人口の割合で分ける。元の合計は必ず守る。
        w.値*case when 二*比>0 then b.人*比**b.段/(八十五*比+九十*比**2+九十五*比**3) else b.人/(八十五+九十+九十五) end as 値),w.値 全部
    from 重み w,lateral (values(85,90,w.八十五,1),(90,95,w.九十,2),(95,null,w.九十五,3)) b(下限,上限,人,段)
)
select * from 分けた;
insert into 埋め.値 by name
select * exclude(日,全部),'率の下がり方を延ばして分ける' 方法,1 版,0 低い側,全部 高い側,日 知り得た日,'85歳以上' 代わりをする欄 from (
    select * from 率で分けた
    union all by name
    select m.* exclude(七十五,八十,八十五,九十,九十五) replace(w.年齢の下限 as 年齢の下限,w.年齢の上限 as 年齢の上限,w.値 as 値,null as 列),m.値 全部
    from 分ける材料 m join (select 産業,そのほかの鍵,年齢の下限,年齢の上限,sum(値) 値 from 率で分けた group by all) w on w.産業=m.産業 and w.そのほかの鍵=m.そのほかの鍵
    where m.性='総数' and m.資料='国勢調査2010_年齢と産業'
);

insert into 埋め.値 by name
with 残り as(select v.*,v.値-t.人 残った from そろえ.値 v join 四人まで t using(資料) where v.世帯の種類='一般世帯' and v.数えた物='人')
select r.* exclude(残った) replace(map{'世帯の人数':b.人数} as そのほかの鍵,b.割合*r.残った as 値,null as 列),'30人以上の一般世帯はないと置く' 方法,1 版,0 低い側,r.残った 高い側,d.日 知り得た日,'5人以上の一般世帯の人' 代わりをする欄
from 残り r join 知った日 d using(資料) cross join (values('世帯人員が5~29人',1),('世帯人員が30~49人',0),('世帯人員が50人以上',0)) b(人数,割合)
union all by name
select v.* replace('総数' as 世帯の種類,v.値+b.割合*r.残った as 値,null as 列),'30人以上の一般世帯はないと置く' 方法,1 版,v.値 低い側,v.値+r.残った 高い側,d.日 知り得た日,'一般世帯と施設等の世帯の和' 代わりをする欄
from 残り r join 知った日 d using(資料) cross join (values('世帯人員が5~29人',1),('世帯人員が30~49人',0),('世帯人員が50人以上',0)) b(人数,割合)
join そろえ.値 v on v.資料=r.資料 and v.世帯の種類='施設等の世帯' and v.数えた物='人' and v.そのほかの鍵['世帯の人数']=b.人数;

-- 5 年前の人が、生き残って同じ市にいたとすると何人かを数え、今の人口との差を出入りとする。
create temp table 出入りの材料(今 varchar,前 varchar,生命表 varchar,倍率 double);
insert into 出入りの材料 select '国勢調査2010_人口_年齢各歳','国勢調査2005_人口_年齢各歳','生命表2005_一宮市',
    -- 2005 年の表は年齢の分からない人を除いてあるので、組み替えた合計に合わせて全年齢に同じ倍率を掛ける。
    (select 値 from そろえ.値 where 資料='国勢調査2010_第1表_人口' and starts_with(数えた物,'平成17年の人'))/(select 値 from そろえ.値 where 資料='国勢調査2005_人口_年齢各歳' and 性='総数' and 年齢の種類='総数' and cardinality(そのほかの鍵)=0);
insert into 出入りの材料 values('国勢調査2020_人口_年齢各歳','国勢調査2015_人口_年齢各歳','生命表2015_市区町村',1);
create temp table 年齢の人 as
select 資料,性,coalesce(年齢の下限,-1) 齢,least(齢//5*5,90) 組,値 人,齢<0 不詳か
from そろえ.値 where 資料 in(select unnest([今,前]) from 出入りの材料) and 国籍='国籍総数' and 数えた物='人' and 性<>'総数' and cardinality(そのほかの鍵)=0 and not 再掲 and 年齢の種類 in('区間','不詳');
create temp table 五歳の人 as
select a.資料,a.性,a.組,sum(a.人) 人,any_value(z.不詳) 不詳,any_value(z.分かる) 分かる
from 年齢の人 a join (select 資料,性,coalesce(sum(人) filter(不詳か),0) 不詳,sum(人) filter(not 不詳か) 分かる from 年齢の人 group by all) z using(資料,性)
where not a.不詳か group by a.資料,a.性,a.組;
create temp table 生き残り as
with t as(select 資料,性,年齢の下限 齢,値 人 from そろえ.値 where 資料 in(select 生命表 from 出入りの材料) and 数えた物='定常人口' and そのほかの鍵['内訳']='Tx'),
u as(select 資料,性,b.組,sum(人) filter(齢=b.組-5) 前,sum(人) filter(齢=b.組) 今,sum(人) filter(齢=b.組+5) 次 from t cross join (select unnest(range(5,95,5)) 組) b group by all)
select 資料,性,組,case when 組=90 then 今/前 else (今-次)/(前-今) end 率 from u;
create temp table 出入り as
with 前の人 as(
    -- 90 歳以上になるのは、5 年前に 85 歳以上だった人の全部。版 1（前の CSV）は、90 歳以上だった人を数え落としている。
    select 資料,性,b.組,w.版,sum(人) 人,any_value(不詳) 不詳,any_value(分かる) 分かる from 五歳の人 cross join (values(1),(2)) w(版) join (select unnest(range(5,95,5)) 組) b on 五歳の人.組=b.組-5 or w.版=2 and b.組=90 and 五歳の人.組=90 group by all
)
select m.今,n.性,n.組,p.版,
    n.人*(n.分かる+n.不詳)/n.分かる/(p.人*(p.分かる+p.不詳)/p.分かる*m.倍率*s.率)-1 率,
    n.人/((p.人+p.不詳)*m.倍率*s.率)-1 低い側,(n.人+n.不詳)/(p.人*m.倍率*s.率)-1 高い側
from 出入りの材料 m join 五歳の人 n on n.資料=m.今 join 前の人 p on p.資料=m.前 and p.性=n.性 and p.組=n.組 join 生き残り s on s.資料=m.生命表 and s.性=n.性 and s.組=n.組;
insert into 出入り select 今,性,0,版,avg(率),min(低い側),max(高い側) from 出入り where 組 in(25,30) group by 今,性,版;
insert into 埋め.値 by name
select v.* replace('五年の純移動率' as 数えた物,o.性 as 性,'区間' as 年齢の種類,o.組 as 年齢の下限,case when o.組<90 then o.組+5 end as 年齢の上限,round(o.率,6) as 値,null as 行,null as 列),
    '人口の差から純移動率を計算する' 方法,o.版 版,o.低い側 低い側,o.高い側 高い側,
    (select max(日) from 知った日 k where k.資料 in(m.今,m.前,m.生命表) or m.倍率<>1 and k.資料='国勢調査2010_第1表_人口') 知り得た日,'5年間の転入と転出' 代わりをする欄
from 出入り o join 出入りの材料 m on m.今=o.今
join (select * from そろえ.値 where 数えた物='人' and 性='総数' and 年齢の種類='総数' and 国籍='国籍総数') v on v.資料=o.今;

create table 埋め.材料 as
select '同じ表の割合で割り振る' 方法,1 版,'国勢調査2010_年齢と配偶関係' 資料,'国勢調査2010_年齢と配偶関係' 材料
union all select '同じ表の割合で割り振る',2,'国勢調査2010_年齢と配偶関係','国勢調査2010_年齢と配偶関係'
union all select '人口の割合で分ける',2,'国勢調査2010_年齢と学歴',unnest(['国勢調査2010_年齢と学歴','国勢調査2010_人口_年齢各歳'])
union all select '県の割合で大学院を分ける',1,'国勢調査2010_年齢と学歴',unnest(['国勢調査2010_年齢と学歴','国勢調査2010_人口_年齢各歳','就業構造基本調査2007_年齢と教育_愛知県'])
union all select '30人以上の一般世帯はないと置く',1,'国勢調査2010_世帯の種類と人数','国勢調査2010_世帯の種類と人数'
union all select m.方法,1,m.資料,x from (values('人口の割合で分ける','国勢調査2010_年齢と産業'),('人口の割合で分ける','国勢調査2010_年齢と学歴'),('率の下がり方を延ばして分ける','国勢調査2010_年齢と産業')) m(方法,資料),lateral (select unnest([m.資料,'国勢調査2010_人口_年齢各歳']) x)
union all select '人口の差から純移動率を計算する',版,今,x from 出入りの材料,lateral (select unnest([今,前,生命表]) x),(values(1),(2)) w(版)
union all select '人口の差から純移動率を計算する',版,今,'国勢調査2010_第1表_人口' from 出入りの材料,(values(1),(2)) w(版) where 倍率<>1;

create view 使う.埋めを含む値 as
select '元の値' 印,null::varchar 作り方,null::integer 版,* exclude(公表の日,公表の日の確かさ,生まれ方,不詳の扱い),null::double 低い側,null::double 高い側,null::varchar 代わりをする欄 from 使う.元の値
union all by name select '計算した値' 印,c.作り方,c.* exclude(作り方),d.日 知り得た日 from そろえ.計算した値 c join (select 資料,知り得た日 日 from (select distinct 資料,知り得た日 from 使う.元の値)) d using(資料)
union all by name select '埋めた値' 印,f.方法 作り方,f.* exclude(方法) from 埋め.値 f;

-- ここから、2010 年の値を 2020 年の表の形に写し直す。どの埋め方を使うかは、帳簿の「写し方」で決める。版 1 は手で写した前の CSV と同じ物、版 2 は直した方法。
create temp table 値の帯 as
select v.* exclude(そのほかの鍵),鍵.帯(年齢の種類,年齢の下限,年齢の上限) 帯,coalesce(そのほかの鍵['妻の年齢'],'総数') 妻,
    cast(map_from_entries(list_filter(map_entries(そのほかの鍵),lambda x:x.key<>'妻の年齢')) as varchar) ほか,
    case when 町の段 is not null then 行 end 町行
from (select *,'元の値' 印,null::integer 写し方 from そろえ.値 where 状態='数' union all by name select c.* exclude(作り方),'計算した値' 印,cast(h.版 as integer) 写し方 from そろえ.計算した値 c left join 帳簿.写し方 h on h.資料=c.資料 and h.方法=c.作り方
    union all by name select f.* exclude(方法,版,低い側,高い側,知り得た日,代わりをする欄),'埋めた値' 印,cast(h.版 as integer) 写し方 from 埋め.値 f join 帳簿.写し方 h on h.資料=f.資料 and h.方法=f.方法 and cast(h.方法の版 as integer)=f.版) v
where 資料 in(select 見本の資料 from 帳簿.昔の形 union all select 元の資料 from 帳簿.昔の形) and 国籍='国籍総数' and (町の段 is null or 町の段 in('1','2'));
-- 同じ欄に 2 つの値がある時は、帳簿で決めた方を使う。
create temp table 元の欄 as
select v.* exclude(写し方),w.版,f.CSV from 値の帯 v join 帳簿.昔の形 f on f.元の資料=v.資料 join (select distinct cast(版 as integer) 版 from 帳簿.写し方) w on v.写し方 is null or v.写し方=w.版
qualify row_number() over(partition by w.版,v.資料,数えた物,性,帯,妻,配偶関係,家族の種類,世帯の種類,産業,学歴,労働力状態,ほか,町行 order by (印='埋めた値')=(f.優先='埋めた値') desc,印='元の値' desc,再掲)=1;
create temp table 見本の欄 as
select f.CSV,v.* from 値の帯 v join 帳簿.昔の形 f on f.見本の資料=v.資料 where 印='元の値' and coalesce(町の段,'1')='1';

-- 年齢の区切りの読み替え。同じ区切りがなければ、すき間なく並ぶ細かい区切りを足す。
create temp table 区切り as
select distinct CSV,'年齢' 軸,帯,年齢の下限 下限,年齢の上限 上限,年齢の種類='区間' and not 再掲 and 印<>'埋めた値' 足せる from 元の欄
union all select distinct CSV,'妻',妻,鍵.区間の下限(妻),鍵.区間の上限(妻),鍵.区間の下限(妻) is not null from 元の欄;
create temp table 細かい区切り as
select distinct a.* exclude(足せる) from 区切り a where 足せる and not exists(
    select 1 from 区切り b where b.CSV=a.CSV and b.軸=a.軸 and b.足せる and b.帯<>a.帯 and b.下限>=a.下限 and coalesce(b.上限,9999)<=coalesce(a.上限,9999));
create temp table 年齢の写し as
with 欲しい as(
    select distinct CSV,'年齢' 軸,帯,年齢の下限 下限,年齢の上限 上限 from 見本の欄 union select distinct CSV,'妻',妻,鍵.区間の下限(妻),鍵.区間の上限(妻) from 見本の欄
),
足す as(
    select w.CSV,w.軸,w.帯,b.帯 元の帯,count(*) over(partition by w.CSV,w.軸,w.帯) 個数,
        min(b.下限) over(partition by w.CSV,w.軸,w.帯)=w.下限 and sum(coalesce(b.上限,9999)-b.下限) over(partition by w.CSV,w.軸,w.帯)=coalesce(w.上限,9999)-w.下限 そろうか
    from 欲しい w join 細かい区切り b on b.CSV=w.CSV and b.軸=w.軸 and b.下限>=w.下限 and coalesce(b.上限,9999)<=coalesce(w.上限,9999)
    where not exists(select 1 from 区切り x where x.CSV=w.CSV and x.軸=w.軸 and x.帯=w.帯)
)
select CSV,軸,帯,帯 元の帯,1 個数 from 欲しい w where exists(select 1 from 区切り x where x.CSV=w.CSV and x.軸=w.軸 and x.帯=w.帯)
union all select CSV,軸,帯,元の帯,個数 from 足す where そろうか;

-- 産業と学歴の読み替え。同じ区分、最小の単位がちょうど合う細かい区分、「区分の写し方」に書いた広い区分の順に探す。
create temp table 区分の写し as
with 元 as(select distinct 版,CSV,k 鍵,case k when '産業' then 産業 else 学歴 end 区分,再掲 from 元の欄 cross join (values('産業'),('学歴')) t(k)),
欲しい as(select distinct 版,CSV,k 鍵,case k when '産業' then 産業 else 学歴 end 区分 from 見本の欄 cross join (values('産業'),('学歴')) t(k) cross join (select distinct 版 from 元)),
同じ as(select distinct w.* from 欲しい w join 元 using(版,CSV,鍵,区分)),
足す as(
    select w.版,w.CSV,w.鍵,w.区分,u.区分 元の区分,count(distinct m.最小単位) 覆う,(select count(*) from 鍵.区分の中身 z where z.鍵=w.鍵 and z.区分=w.区分) 全部
    from 欲しい w join (select distinct 版,CSV,鍵,区分 from 元 where not 再掲) u using(版,CSV,鍵) join 鍵.区分の中身 m on m.鍵=u.鍵 and m.区分=u.区分
    where w.鍵='産業' and not exists(select 1 from 同じ s where s.版=w.版 and s.CSV=w.CSV and s.鍵=w.鍵 and s.区分=w.区分)
        and not exists(select 1 from 鍵.区分の中身 z where z.鍵=u.鍵 and z.区分=u.区分 and not exists(select 1 from 鍵.区分の中身 y where y.鍵=w.鍵 and y.区分=w.区分 and y.最小単位=z.最小単位))
        and u.区分<>'農業' group by all
)
select 版,CSV,鍵,区分,区分 元の区分,1 個数,false 広いか from 同じ
union all select 版,CSV,鍵,区分,元の区分,count(*) over(partition by 版,CSV,鍵,区分),false from 足す qualify sum(覆う) over(partition by 版,CSV,鍵,区分)=全部
union all select w.版,w.CSV,w.鍵,w.区分,c.元の区分,1,true from 欲しい w join 帳簿.区分の写し方 c on c.鍵=w.鍵 and c.区分=w.区分 and cast(c.版 as integer)=w.版 where not exists(select 1 from 同じ s where s.版=w.版 and s.CSV=w.CSV and s.鍵=w.鍵 and s.区分=w.区分);

create schema 写し;
create table 写し.欄 as
with 町 as(select distinct 版,CSV,町行 from 元の欄),
要る as(select t.*,c.版,c.町行 元の町行 from 見本の欄 t join 町 c using(CSV)),
当てはめ as(
    select t.版,t.CSV,t.行,t.列,t.元の町行,u.値,u.印,a.個数*b.個数*i.個数*g.個数 要る数,g.広いか
    from 要る t
    join 年齢の写し a on a.CSV=t.CSV and a.軸='年齢' and a.帯=t.帯
    join 年齢の写し b on b.CSV=t.CSV and b.軸='妻' and b.帯=t.妻
    join 区分の写し i on i.版=t.版 and i.CSV=t.CSV and i.鍵='産業' and i.区分=t.産業
    join 区分の写し g on g.版=t.版 and g.CSV=t.CSV and g.鍵='学歴' and g.区分=t.学歴
    join 元の欄 u on u.版=t.版 and u.CSV=t.CSV and u.帯=a.元の帯 and u.妻=b.元の帯 and u.産業=i.元の区分 and u.学歴=g.元の区分 and u.数えた物=t.数えた物 and u.性=t.性
        and u.配偶関係=t.配偶関係 and u.家族の種類=t.家族の種類 and u.世帯の種類=t.世帯の種類 and u.労働力状態=t.労働力状態 and u.ほか=t.ほか and u.町行 is not distinct from t.元の町行
),
足した as(
    select 版,CSV,行,列,元の町行,sum(値) 値,case when bool_or(印='埋めた値') then '埋めた値' when bool_or(広いか) then '広い区分の値' when count(*)>1 then '計算した値' else min(印) end 印
    from 当てはめ group by 版,CSV,行,列,元の町行 having count(値)=any_value(要る数)
)
-- 足す順番で小数の終わりの桁が変わるので、版 2 は、埋めた値と計算した値だけを丸めて、何度作っても同じにする。元の値は丸めない。版 1 は前の CSV に合わせて、丸めない。
select t.版,t.CSV,t.行,t.列,t.元の町行 町行,case when t.版=1 or s.印='元の値' then s.値 else round(s.値,6) end 値,coalesce(s.印,'不明') 印 from 要る t left join 足した s on s.版=t.版 and s.CSV=t.CSV and s.行=t.行 and s.列=t.列 and s.元の町行 is not distinct from t.元の町行;

create view 確かめ.埋めて止まる理由 as
select format('{}: 埋めた値 {} 欄に、幅、方法、知り得た日のどれかがない',資料,count(*)) 内容 from 埋め.値 where 値 is null or 方法='' or 版<1 or 低い側 is null or 高い側 is null or 知り得た日 is null group by 資料
union all select format('{}: 「{}」の値が幅の外にある（{} 欄）',資料,方法,count(*)) from 埋め.値 where 値<低い側-0.0001 or 値>高い側+0.0001 group by 資料,方法
union all select format('{}: 「{}」が、帳簿の埋め方にない',資料,方法) from 埋め.値 f where not exists(select 1 from 帳簿.埋め方 h where h.方法=f.方法 and cast(h.版 as integer)=f.版) group by 資料,方法
union all select format('{}: 「{}」の材料が書かれていない',資料,方法) from 埋め.値 f where not exists(select 1 from 埋め.材料 m where m.方法=f.方法 and m.版=f.版 and m.資料=f.資料) group by 資料,方法
union all select format('{}: 「{}」で分けた和が、元の合計と {} 組で違う',資料,方法,count(*)) from (
    select 資料,方法,sum(値) 和,any_value(高い側) 全部 from 埋め.値 where 代わりをする欄='85歳以上' group by 資料,方法,版,性,産業,学歴,そのほかの鍵,再掲
) where abs(和-全部)>0.0001 group by 資料,方法
union all select format('{}: 大学と大学院の和が、元の「大学・大学院」と {} 組で違う',資料,count(*)) from (
    select 資料,sum(値) 和,any_value(高い側) 全部 from 埋め.値 where 代わりをする欄='大学・大学院' group by 資料,方法,版,性,年齢の種類,年齢の下限,年齢の上限
) where abs(和-全部)>0.0001 group by 資料
union all select format('「写し方」の {} の「{}」版 {} が、帳簿の埋め方にない',資料,方法,方法の版) from 帳簿.写し方 w where 方法の版 is not null and not exists(select 1 from 帳簿.埋め方 h where h.方法=w.方法 and h.版=w.方法の版)
union all select format('{}: 計算した値が 0 より小さい欄が {} ある',資料,count(*)) from そろえ.計算した値 where 値<0 group by 資料;
