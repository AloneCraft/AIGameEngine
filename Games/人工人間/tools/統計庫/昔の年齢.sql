-- 遠い昔の、年齢 3 区分の割合。今の形を借りる代わりに、人口の増え方と平均寿命から形を組み立てる。
-- 生まれる率と死ぬ率が長く変わらない人口では、ある年齢の人の割合は、「その年齢まで生き残る割合」と「その人たちが生まれた頃の人口の小ささ」の掛け算になる。

-- 平均寿命ごとの標準の生命表。国連の生命表の、似た平均寿命の国と年をまとめ、真ん中の値を取る。
create table 必ず.標準の生命表 as
with 生 as(select 国,年,case when 年齢の下限<5 then 0 else 年齢の下限 end 年齢,sum(文字::double)/1e5 延べ from 元の世界 where 資料='国連_世界人口推計2024_生命表' and 国<>'WLD' group by all),
級 as(select 国,年,floor(sum(延べ)/2.5)*2.5+1.25 寿命 from 生 group by all)
select 寿命,年齢,median(延べ) 延べ,count(*)::integer 数 from 生 join 級 using(国,年) group by all having count(*)>=10;

-- 昔の平均寿命。日本は、1870 年 36 年、1895 年 40 年、1910 年 43 年（岡崎陽一の推計の男女の平均）。1870 年より前は、農村の記録が 30 年から 45 年ほどに散らばるので、36 年のままとする［仮定］。
-- ほかの国は、1870 年までを 33 年とし、1950 年の国連の値まで直線で動いたとする［仮定］。
create table 必ず.寿命の節 as
select 'JPN' 国,年,寿命 from (values(1,36.0),(1870,36.0),(1895,39.6),(1910,42.8),(1920,43.0)) t(年,寿命)
union all select 国,年,case when 年=1950 then 五十 else least(五十,33) end from (select 国,文字::double 五十 from 元の世界 where 資料='国連_世界人口推計2024_指標' and 項目='平均寿命' and 性='総数' and 年=1950 and 国<>'JPN'),(values(1),(1870),(1950)) t(年);

-- 模型だけで組み立てた形。増え方は、その年までの 30 年の平均を使う。「ずれ」は、平均寿命を動かして試すための数。
create macro 必ず.年齢の模型(問う年,ずれ) as table
with 増え方 as(select a.国,ln(a.値/b.値)/30 率 from 必ず.国の人口 a join 必ず.国の人口 b on b.国=a.国 and b.年=a.年-30 where a.年=greatest(問う年,31) and a.値>0 and b.値>0),
寿命 as(
    select a.国,least(83.75,greatest(26.25,a.寿命+(b.寿命-a.寿命)*(問う年-a.年)/(b.年-a.年)+ずれ)) 寿命 from (select 国,年,寿命,lead(年) over(partition by 国 order by 年) 次 from 必ず.寿命の節) a join 必ず.寿命の節 b on b.国=a.国 and b.年=a.次
    where 問う年>=a.年 and (問う年<a.次 or 問う年=a.次 and 問う年 in(1920,1950) and not exists(from 必ず.寿命の節 c where c.国=a.国 and c.年>a.次))),
重み as(select 国,l.年齢,exp(-率*(l.年齢+2.5))*sum(延べ*greatest(0,1-abs(l.寿命-j.寿命)/2.5)) 値 from 寿命 j join 増え方 using(国) join 必ず.標準の生命表 l on abs(l.寿命-j.寿命)<2.5 group by 国,l.年齢,率)
select 国,case when 年齢<15 then 0 when 年齢<65 then 1 else 2 end 区分,sum(値)/sum(sum(値)) over(partition by 国) 割合 from 重み group by 1,2;

-- 模型の試し。1950 年の国連の形を、模型だけで当てる。平均寿命は、7 年短い時と長い時も試し、昔の寿命が分からないことを幅に入れる。
create table 必ず.年齢の模型の試し as
with 本当 as(select 国,case 年齢 when '0～14歳' then 0 when '15～64歳' then 1 else 2 end 区分,割合 from 必ず.国の割合 where 年=1950 and 性='総数' and 年齢<>'総数'),
当てた as(select -7 ずれ,* from 必ず.年齢の模型(1950,-7) union all select 0,* from 必ず.年齢の模型(1950,0) union all select 7,* from 必ず.年齢の模型(1950,7))
select ずれ,国,区分,m.割合 当てた,h.割合 本当,ln(h.割合/m.割合) 比 from 当てた m join 本当 h using(国,区分) join 必ず.国の人口 p using(国) where p.年=1950 and p.値>1e6 and 国 not in('WLD','JPN');
create table 必ず.年齢の模型の幅 as select 必ず.年齢の名(区分) 年齢,least(0,quantile_cont(比,0.05)) 下,greatest(0,quantile_cont(比,0.95)) 上 from 必ず.年齢の模型の試し group by 1;

-- 形の基。日本は 1920 年の国勢調査、ほかの国は 1950 年の国連の推計。
create table 必ず.形の基 as
select 国,1950 基の年,性,年齢,割合 from 必ず.国の割合 where 年=1950 and 国<>'JPN'
union all select 'JPN',1920,a.性,a.年齢,a.値/t.値 from 必ず.支点 a join 必ず.支点 t on t.地域コード=a.地域コード and t.年=a.年 and t.性='総数' and t.年齢='総数' where a.地域コード='00000' and a.年=1920;

-- その年の形。基の年の形と模型を混ぜる。基の年の重みは、30 年離れるごとに約 3 分の 1 になる。1 つの年齢の中の男女の割合は、基の年のまま。
create macro 必ず.昔の形(問う年) as table
with 重さ as(select 国,any_value(基の年) 基の年,exp(-(any_value(基の年)-問う年)/30.0) 重み from 必ず.形の基 group by 国 having any_value(基の年)>問う年),
年齢だけ as(select b.国,b.年齢,b.割合 前,重み*b.割合+(1-重み)*coalesce(m.割合,b.割合) 新 from 必ず.形の基 b join 重さ using(国) left join 必ず.年齢の模型(問う年,0) m on m.国=b.国 and 必ず.年齢の名(m.区分)=b.年齢 where b.性='総数' and b.年齢<>'総数'),
細かい as(select b.国,b.性,b.年齢,b.割合*y.新/y.前 割合,y.新/y.前 倍 from 必ず.形の基 b join 年齢だけ y using(国,年齢) where b.性<>'総数'),
全部 as(select 国,coalesce(性,'総数') 性,coalesce(年齢,'総数') 年齢,sum(割合) 割合,case when grouping(年齢)=0 then any_value(倍) end 倍 from 細かい group by 国,grouping sets((性,年齢),(性),(年齢),()))
select z.国,z.性,z.年齢,z.割合,z.倍,
    -- 幅も、基の年から動く幅と、模型の幅を、同じ重みで混ぜる。基の年から動く幅は 30 年で止める。その先は模型の重みのほうが大きい。
    重み*coalesce(w.下,0)-(1-重み)*sqrt(coalesce(m.下*m.下,0)+case when z.性='総数' then 0 else s.下*s.下 end) 下,
    重み*coalesce(w.上,0)+(1-重み)*sqrt(coalesce(m.上*m.上,0)+case when z.性='総数' then 0 else s.上*s.上 end) 上
from 全部 z join 重さ using(国) left join 必ず.年齢の模型の幅 m using(年齢)
    left join 必ず.幅 w on w.種類='国の年齢を昔へ' and w.問い=必ず.問い(z.性,z.年齢) and w.離れ=least(30,基の年-問う年)
    join 必ず.幅 s on s.種類='国の年齢を昔へ' and s.問い='性' and s.離れ=least(30,基の年-問う年);

create view 必ず.昔の年齢の止まる理由 as
select '昔の年齢: '||年||' 年に、割合の和が 1 でない国が '||count(*)||' ある' 内容 from (
    select 年,国,sum(割合) 和,count(*) 数 from (select 1 年,* from 必ず.昔の形(1) union all select 1600,* from 必ず.昔の形(1600) union all select 1919,* from 必ず.昔の形(1919)) where 性<>'総数' and 年齢<>'総数' group by all) where not(abs(和-1)<1e-9 and 数=6) group by 年
union all select '昔の年齢: 国の数が足りない' where (select count(distinct 国) from 必ず.昔の形(1700))<>(select count(distinct 国) from 必ず.形の基);
