-- 純移動率の計算。一宮市のデータベースと、市ごとの一式の、両方が使う。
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
