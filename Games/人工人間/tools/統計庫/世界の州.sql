-- 世界の州と県。日本は国勢調査で答えるので外す。州が 1 つしかない国は、国の答えと同じなので外す。
create table 必ず.州 as
with 数 as(select *,count(*) over(partition by 国) 国の中の数,sum(格子の人口) over(partition by 国) 国の格子 from 州の格子),
使う as(from 数 where 国<>'JPN' and 国の中の数>1 and 格子の人口>0)
select 記号,国,名,英語名,規格の記号,地方,格子の人口,格子の人口/国の格子 格子の割合 from 使う;

-- 昔の表のある国の、州の割合。昔の表が 2 つの州を合わせている時は、今の人口の割合で分ける。
create table 必ず.州の昔の割合 as
with つながり as(select 資料,昔の名,unnest(string_split(州,';')) 規格の記号 from 州の昔のつながり union all select distinct 'アメリカ',名,'US-'||名 from 州の昔 where 資料='アメリカ'),
分けた as(
    select h.資料,h.年,s.記号,h.値*s.格子の人口/sum(s.格子の人口) over(partition by h.資料,h.年,h.名) 値
    from 州の昔 h join つながり k on k.資料=h.資料 and k.昔の名=h.名 join 必ず.州 s using(規格の記号) where h.年<=2023)
select 記号,資料,年,値/sum(値) over(partition by 資料,年) 割合 from 分けた;

-- 割合の節。昔の表のある州は、その年の値。昔の表が 2023 年まで届かない州と、昔の表のない州は、2023 年の格子の割合を足す。
create table 必ず.州の節 as
select 記号,年,割合,資料 元 from 必ず.州の昔の割合
union all select 記号,2023,格子の割合,'格子' from 必ず.州 where 記号 not in(select 記号 from 必ず.州の昔の割合 where 年=2023);
create view 必ず.州の端 as select 記号,min(年) 初め,max(年) 終わり,count(*)=1 格子だけ from 必ず.州の節 group by 記号;

-- 割合を動かさない時の外れ。日本の県（1920 年から 2020 年）、アメリカの州、中国の省で、割合が何倍になったかを数える。
create table 必ず.州の試し as
with 県 as(select 地域コード 記号,'日本' 国,年,値/sum(値) over(partition by 年) 割合 from 必ず.県の人口の材料 where 年%10=0 union all select 記号,資料,年,割合 from 必ず.州の昔の割合 where 年%10=0)
select a.国,case when b.年<a.年 then '昔へ' else '先へ' end 向き,abs(a.年-b.年) 離れ,b.割合/a.割合 比 from 県 a join 県 b on b.国=a.国 and b.記号=a.記号 and b.年<>a.年;
-- 格子そのものの外れ。国の合計が国連の値と 15% までで合い、5 つ以上の州がそろう国だけで比べる。
create table 必ず.州の格子の試し as
with 合う as(
    select a.国,a.規格の記号,a.g,b.値 v from (select 国,規格の記号,sum(格子の人口) g from 州の格子 group by all) a join (select 規格の記号,any_value(値) 値 from 公 group by 1 having count(*)=1) b using(規格の記号)),
国 as(select 国,sum(g) sg,sum(v) sv,count(*) n from 合う group by 1),
使う as(select c.* from 国 c join 必ず.国の人口 p on p.国=c.国 and p.年=2020 where c.n>=5 and c.sv/p.値 between 0.85 and 1.15 and c.sg/c.sv between 0.8 and 1.25)
select 国,規格の記号,g 人口,(v/sv)/(g/sg) 比 from 合う join 使う using(国);

create macro 必ず.州の級(人口) as case when 人口<300000 then 0 when 人口<3000000 then 1 else 2 end;
create table 必ず.州の格子の幅 as select 必ず.州の級(人口) 級,count(*) 数,ln(quantile_cont(比,0.05)) 下,ln(quantile_cont(比,0.95)) 上 from 必ず.州の格子の試し group by 1;
-- 国ごとに州の数と年の数が違うので、国の重みをそろえて数える。試した所より遠い離れは、平方根で広げる。
create table 必ず.州の動きの幅 as
with 国ごと as(select 国,向き,離れ,quantile_cont(ln(比),0.05) 下,quantile_cont(ln(比),0.95) 上 from 必ず.州の試し group by all),
-- どの国の動き方に似るかは分からないので、一番広い国の幅を使う。
広い as(select 向き,離れ,min(下) 下,max(上) 上 from 国ごと group by all),
端 as(select 向き,max(離れ) 最大 from 広い group by 1),
並べた as(select 向き,離れ,min(下) over w 下,max(上) over w 上 from 広い window w as(partition by 向き order by 離れ)),
引く as(select 端.向き,最大,d::integer 離れ,least(最大,(ceil(d/10.0)*10)::integer) 使う from 端,range(1,2100) t(d))
select q.向き,q.離れ,p.下*sqrt(q.離れ/least(q.離れ,最大)) 下,p.上*sqrt(q.離れ/least(q.離れ,最大)) 上 from 引く q join 並べた p on p.向き=q.向き and p.離れ=q.使う;

-- その年の、日本のほかの全部の国の、州と県。
create macro 必ず.その年の州(問う年) as table
with 端 as(select e.*,greatest(e.初め,least(e.終わり,問う年)) 使う年 from 必ず.州の端 e),
前 as(select t.記号,arg_max(n.年,n.年) 年,arg_max(n.割合,n.年) 割合,arg_max(n.元,n.年) 元 from 端 t join 必ず.州の節 n on n.記号=t.記号 and n.年<=t.使う年 group by 1),
後 as(select t.記号,arg_min(n.年,n.年) 年,arg_min(n.割合,n.年) 割合 from 端 t join 必ず.州の節 n on n.記号=t.記号 and n.年>=t.使う年 group by 1),
割合 as(
    select t.記号,case when 後.年=前.年 then 前.割合 else 前.割合+(後.割合-前.割合)*(t.使う年-前.年)/(後.年-前.年) end 割合,t.使う年-問う年 昔への離れ,問う年-t.使う年 先への離れ,t.格子だけ,t.使う年,前.元
    from 端 t join 前 using(記号) join 後 using(記号)),
足した as(select s.*,r.割合/sum(r.割合) over(partition by s.国) 割合,r.* exclude(記号,割合) from 必ず.州 s join 割合 r using(記号)),
幅つき as(
    select a.*,k.値*a.割合 値,k.下 国の下,k.上 国の上,k.値 国の値,k.段 国の段,k.方法 国の方法,coalesce(w.下,0) 動き下,coalesce(w.上,0) 動き上,case when a.元='格子' or a.格子だけ then g.下 else 0 end 格子下,case when a.元='格子' or a.格子だけ then g.上 else 0 end 格子上
    from 足した a join 必ず.国の人口 k on k.国=a.国 and k.年=問う年
        left join 必ず.州の動きの幅 w on w.向き=case when a.昔への離れ>0 then '昔へ' else '先へ' end and w.離れ=greatest(a.昔への離れ,a.先への離れ)
        join 必ず.州の格子の幅 g on g.級=必ず.州の級(a.格子の人口))
select 記号 地域コード,名||'（'||n.国名||'）' 地域名,問う年::integer 年,'総数' 性,'総数' 年齢,round(値)::bigint 値,
    round(値*exp(-sqrt(pow(ln(国の値/国の下),2)+pow(動き下,2)+pow(格子下,2))))::bigint 下,round(値*exp(sqrt(pow(ln(国の上/国の値),2)+pow(動き上,2)+pow(格子上,2))))::bigint 上,
    case when 国の段='見通し' then '見通し' when 昔への離れ>50 or 国の段='遠い材料' then '遠い材料' else '近い材料' end 段,
    case when 昔への離れ=0 and 先への離れ=0 and 元<>'格子' then 元||'の州ごとの表の割合を、国の人口に掛けた。国は、' else 使う年||' 年の割合を、国の人口に掛けた。今の範囲に住んでいた人の数を表す。国は、' end||国の方法 方法
from 幅つき join 国の番号 n using(国) where 国の値>0;

-- 検算。州の和が国の人口と合い、値が幅の中にあること。
create view 必ず.州の止まる理由 as
select '世界の州: '||t.年||' 年に、州の和が国と違う国がある' 内容 from (
    select 年,substr(地域コード,1,3) 国,sum(値) 和 from (from 必ず.その年の州(1) union all from 必ず.その年の州(1850) union all from 必ず.その年の州(1950) union all from 必ず.その年の州(2015) union all from 必ず.その年の州(2023) union all from 必ず.その年の州(2100)) a group by all) t
    join (select 年,sum(値) 国の和 from 必ず.国の人口 where 国 in(select 国 from 必ず.州) group by 1) k using(年) group by t.年 having abs(sum(t.和)/any_value(k.国の和)-1)>0.0001
union all select '世界の州: 値が幅の外にある' where exists(from 必ず.その年の州(1950) where 値<下 or 値>上)
union all select '世界の州: 昔の表とつながらない所が '||count(*)||' ある' from (select distinct 資料,名 from 州の昔 where 名<>'Taiwan') h where not exists(from 州の昔のつながり k where k.資料=h.資料 and k.昔の名=h.名) and not(h.資料='アメリカ' and 'US-'||h.名 in(select 規格の記号 from 必ず.州)) having count(*)>0
union all select '世界の州: 日本の県の格子と国勢調査の違いが大きい' from (select median(abs(比-1)) 外れ from 必ず.州の格子の試し where 国='JPN') where 外れ>0.03;
