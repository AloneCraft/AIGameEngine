-- 生まれた人、亡くなった人、結婚、離婚の件数と、寿命。2004 年から、公式の表のある最後の年までは公式の件数。
-- 県は 1950 年から 5 年ごとにも公式の件数がある。ほかの年は、日本全体の件数を、その年の地域の人口と、その地域らしさ（日本全体との比）で分ける。

-- 亡くなる人の数は、65 歳以上の人の多さで決まる。65 歳以上の 1 人を、若い人の何人分と数えるか。
-- 昔は若い人も多く亡くなったので、年ごとに変える［仮定。1920 年、2010 年、2025 年の、年齢別の死亡の、おおよその割合から置いた］。
create macro 出来事.年寄りの重み(年) as case when 年<=1920 then 4 when 年<=2010 then 4*pow(19.0/4,(年-1920)/90.0) when 年<2025 then 19*pow(27.0/19,(年-2010)/15.0) else 27 end;
create macro 出来事.基の値(何,年,若い,働く,年寄り) as case when 何='死亡' then 若い+働く+出来事.年寄りの重み(年)*年寄り else 働く end;
-- 公式の件数のある、最後の年。毎年の更新で 1 年ずつ進む。
create table 出来事.最後 as select max(年)::integer 年 from 出来事.元 where 何='出生' and 地域コード='00000';
create macro 出来事.最後の年() as (select 年 from 出来事.最後);
create macro 出来事.級(件) as case when 件<10 then 0 when 件<100 then 1 when 件<1000 then 2 else 3 end;
-- 地域らしさは、離れた年ほど日本全体に近づける。50 年で、違いが約 3 分の 1 になる［仮定。1950 年までの県の件数で試すと、25 年や 100 年と大きくは変わらない］。
create macro 出来事.弱める(離れ) as exp(-greatest(離れ,0)/50.0);

-- 2004 年から 2009 年は、県ごとの総覧がないので、「すがた」の表の数を使う。山梨県だけは、2 つに分かれた村の分が 2006 年まで抜けている。
-- 昔の市町村は、2020 年 10 月 1 日の市町村に足し合わせる。2 つ以上に分かれた町村が入る市は、使わない。
create table 出来事.数えた as
select e.何,e.年,m.市のコード 地域コード,sum(e.値) 値
from 出来事.元 e join 出来事.今へ k on k.資料=e.資料 and k.コード=e.地域コード join 地域.市にまとめる m on m.コード=k.今のコード
where e.何 in('出生','死亡','結婚','離婚') and e.地域コード not like '%000' and m.市のコード in(select 地域コード from 必ず.市の名簿)
group by all having not bool_or(k.分かれた or e.値 is null)
union all select 何,年,地域コード,値 from 出来事.元 where 何 in('出生','死亡','結婚','離婚') and 地域コード like '%000' and (資料 like '%総覧%' or 資料 like '%のすがた%' or 年<2004) and 値 is not null;

create table 出来事.材料 as
with 国 as(
    -- 1972 年までの日本全体の件数には、沖縄県が入っていない。
    select c.何,c.年,c.値/(出来事.基の値(c.何,c.年,p.若い,p.働く,p.年寄り)-case when c.年<=1972 then 出来事.基の値(c.何,c.年,o.若い,o.働く,o.年寄り) else 0 end) 率
    from 出来事.数えた c join 出来事.人 p using(年,地域コード) join 出来事.人 o on o.年=c.年 and o.地域コード='47000' where c.地域コード='00000')
select c.何,c.年,c.地域コード,c.値,n.率*出来事.基の値(c.何,c.年,p.若い,p.働く,p.年寄り) 期待 from 出来事.数えた c join 出来事.人 p using(年,地域コード) join 国 n on n.何=c.何 and n.年=c.年 where c.年>=1950;

-- 地域らしさ。日本全体の率で起きると見た件数との比。件数の少ない町は、10 件分だけ県の比へ寄せる［仮定］。
create table 出来事.らしさ as
with 端 as(select * from (values('前',2004,2008,2006)) t(端,始め,終わり,真ん中) union all select '後',年-4,年,年-2 from 出来事.最後),
和 as(select 何,端,真ん中,地域コード,sum(値) 値,sum(期待) 期待 from 出来事.材料 join 端 on 年 between 始め and 終わり group by all having count(*)=5)
select a.何,a.端,a.真ん中,a.地域コード,case when a.地域コード like '%000' then a.値/a.期待 else (a.値+10*k.値/k.期待)/(a.期待+10) end 比
from 和 a join 和 k on k.何=a.何 and k.端=a.端 and k.地域コード=left(a.地域コード,2)||'000';

-- 隠して当てる試し。片方の 5 年だけから、残りの年を当てる。日本全体の件数は、分かっているとする。
create table 出来事.試し as
select m.何,m.年,m.地域コード,m.地域コード like '%000' 県か,s.端,abs(m.年-s.真ん中) 離れ,出来事.級(m.期待) 級,m.値,m.期待*exp(ln(s.比)*出来事.弱める(abs(m.年-s.真ん中)-2)) 当てた値
from 出来事.材料 m join 出来事.らしさ s using(何,地域コード) where m.地域コード<>'00000' and m.年>=2004 and abs(m.年-s.真ん中)>2
    -- 原発の事故で、町の全員が避難した町は、住民票の人の出来事が続くのに、国勢調査の人口が 0 に近い。試しには使わない。
    and m.地域コード not in(select a.地域コード from 出来事.人 a join 出来事.人 b using(地域コード) where a.年=2010 and b.年=2015 and b.若い+b.働く+b.年寄り<(a.若い+a.働く+a.年寄り)/3);
create table 出来事.幅 as
select 何,県か,級,case when 離れ<8 then 5 when 離れ<13 then 10 else 15 end 離れ,count(*) 個,-quantile_cont(ln((値+0.5)/(当てた値+0.5)),0.05) 下,quantile_cont(ln((値+0.5)/(当てた値+0.5)),0.95) 上,avg(abs(値/nullif(当てた値,0)-1)) 外れ
from 出来事.試し group by all;

-- 県らしさ。公式の件数のある年の節を並べる。
create table 出来事.県の節 as
select 何,地域コード,年,値/期待 比 from 出来事.材料 where 地域コード like '%000' and 地域コード<>'00000' and 年<2004
union all select 何,地域コード,真ん中,比 from 出来事.らしさ where 地域コード like '%000';
-- 遠い昔へ伸ばす試し。県の 2004 年から 2008 年だけから、1950 年までの県の件数を当てる。
create table 出来事.遠い試し as
select m.何,m.地域コード,2006-m.年 離れ,t.長さ,ln(m.値/m.期待)-ln(s.比)*exp(-(2004-m.年)/t.長さ) 外れ
from 出来事.材料 m join 出来事.らしさ s using(何,地域コード) cross join (values(25.0),(50.0),(100.0),(1e9)) t(長さ) where m.地域コード like '%000' and m.地域コード<>'00000' and m.年<2004 and s.端='前';
create table 出来事.遠い幅 as
with 生 as(select 何,離れ,-quantile_cont(外れ,0.05) 下,quantile_cont(外れ,0.95) 上 from 出来事.遠い試し where 長さ=50 group by all)
-- 遠いほど狭くなることはないと見る。
select 何,離れ,greatest(0,max(下) over(partition by 何 order by 離れ)) 下,greatest(0,max(上) over(partition by 何 order by 離れ)) 上 from 生;
create macro 出来事.遠い(離れ) as least(56,greatest(6,1+5*round((離れ-1)/5.0)));

-- 日本全体の、率の動き。1947 年からの、直前の 5 年の平均の率からの変わり方。
create table 出来事.国の幅 as
with 率 as(select c.何,c.年,ln(c.値/p.値) 率 from 出来事.数えた c join 必ず.国の人口 p on p.国='JPN' and p.年=c.年 where c.地域コード='00000' and c.年>=1950),
基 as(select 何,年,avg(率) over(partition by 何 order by 年 rows between 4 preceding and current row) 率 from 率),
生 as(select b.何,d.離れ,greatest(0,-quantile_cont(a.率-b.率,0.05)) 下,greatest(0,quantile_cont(a.率-b.率,0.95)) 上 from (values(5),(10),(20),(30),(40)) d(離れ) join 基 b on true join 率 a on a.何=b.何 and a.年=b.年+d.離れ group by all)
-- 遠いほど、幅は狭くならないと見る。
select 何,離れ,max(下) over(partition by 何 order by 離れ) 下,max(上) over(partition by 何 order by 離れ) 上 from 生;
-- 表の始まりより前と、終わりより後に使う、日本全体の率。
create table 出来事.端の率 as
select c.何,case when c.年<1910 then '前' else '後' end 端,sum(c.値)/sum(出来事.基の値(c.何,c.年,p.若い,p.働く,p.年寄り)) 率
from 出来事.数えた c join 出来事.人 p using(年,地域コード) where 地域コード='00000' and (c.年 between 1899 and 1903 or c.年 between 出来事.最後の年()-4 and 出来事.最後の年()) group by all;

-- 寿命。男と女の、0 歳の平均余命。2020 年より前の市町村は、今と同じコードの所だけを使う。
create table 出来事.寿命 as
with 元 as(select e.年,case when e.地域コード='13100' then '13100' else k.今のコード end 地域コード,substr(e.何,4) 性,e.値,k.分かれた from 出来事.元 e join 出来事.今へ k on k.資料=e.資料 and k.コード=e.地域コード where e.何 like '寿命%' and e.地域コード not like '%000'
    union all select 年,地域コード,substr(何,4),値,false from 出来事.元 where 何 like '寿命%' and 地域コード like '%000'),
男女 as(select 年,地域コード,性,any_value(値) 値 from 元 group by all having count(*)=1 and not bool_or(分かれた) and count(値)=1),
全 as(select * from 男女 union all select 年,地域コード,'総数',avg(値) from 男女 group by all having count(*)=2)
select a.年,a.地域コード,a.性,a.値,a.値-n.値 差 from 全 a join 全 n on n.年=a.年 and n.性=a.性 and n.地域コード='00000' where a.地域コード like '%000' or a.地域コード in(select 地域コード from 必ず.市の名簿);
create table 出来事.寿命の幅 as
select a.性,a.地域コード like '%000' 県か,b.年-a.年 離れ,count(*) 個,-quantile_cont(b.差-a.差,0.05) 下,quantile_cont(b.差-a.差,0.95) 上 from 出来事.寿命 a join 出来事.寿命 b using(地域コード,性) where a.地域コード<>'00000' and b.年>a.年 group by all;

-- 日本全体の寿命（男女の平均）。1920 年までは昔の推計、1950 年からは国連の推計と見通し。間の戦争の年は、直線でつなぐ。
create table 出来事.国の寿命 as
select 年,寿命 from 必ず.寿命の節 where 国='JPN' union all select 年,any_value(文字::double) from 元の世界 where 資料='国連_世界人口推計2024_指標' and 項目='平均寿命' and 性='総数' and 国='JPN' and 年>=1950 group by 年;

-- 窓口。その年の、地域ごとの件数。
create macro 出来事.その年(問う年) as table
with 人 as(select 地域コード,sum(値) filter(年齢='0～14歳') 若い,sum(値) filter(年齢='15～64歳') 働く,sum(値) filter(年齢='65歳以上') 年寄り,sum(値) 総数,sum(下) 下,sum(上) 上 from 必ず.その年の日本(問う年) where 性='総数' and 年齢<>'総数' group by 地域コード),
何たち as(select unnest(['出生','死亡','結婚','離婚']) 何),
基 as(select 何,p.*,出来事.基の値(何,問う年,若い,働く,年寄り) 基 from 人 p cross join 何たち),
前の年 as(select 何,arg_max(値,年) 値,max(年) 年 from 出来事.数えた where 地域コード='00000' and 年<=問う年 group by 何),
後の年 as(select 何,arg_min(値,年) 値,min(年) 年 from 出来事.数えた where 地域コード='00000' and 年>=問う年 group by 何),
-- 日本全体の件数。1947 年から 1972 年の公式の件数には、沖縄県が入っていない。
国 as(
    select b.何,b.基,case
        when a.年=問う年 and 問う年 between 1947 and 1972 then a.値*b.基/(b.基-o.基)
        when a.年=問う年 then a.値
        when a.年 is not null and z.年 is not null then a.値+(z.値-a.値)*(問う年-a.年)/(z.年-a.年)
        else e.率*b.基 end 値,
        a.年=問う年 数えたか,a.年 is not null and z.年 is not null and a.年<>問う年 資料がない,greatest(1899-問う年,問う年-出来事.最後の年(),0) 外
    from 基 b join 基 o on o.何=b.何 and o.地域コード='47000' left join 前の年 a on a.何=b.何 left join 後の年 z on z.何=b.何
        left join 出来事.端の率 e on e.何=b.何 and e.端=case when 問う年<1899 then '前' else '後' end
    where b.地域コード='00000'),
国の答 as(select n.*,coalesce(w.下,0)*sqrt(greatest(1,n.外/40)) 下幅,coalesce(w.上,0)*sqrt(greatest(1,n.外/40)) 上幅 from 国 n left join 出来事.国の幅 w on w.何=n.何 and n.外>0 and w.離れ=case when n.外<=5 then 5 when n.外<=10 then 10 when n.外<=20 then 20 when n.外<=30 then 30 else 40 end),
-- その年の県らしさ。節の間は直線でつなぎ、1950 年より前と、公式の件数の最後の年より後は、日本全体へ近づける。
県節 as(select *,lead(年) over(partition by 何,地域コード order by 年) 次の年,lead(比) over(partition by 何,地域コード order by 年) 次の比,min(年) over(partition by 何,地域コード) 初め from 出来事.県の節),
県の比 as(select 何,地域コード 県,case when 問う年<初め then exp(ln(比)*出来事.弱める(初め-問う年)) when 次の年 is null then exp(ln(比)*出来事.弱める(問う年-年-2)) else exp(ln(比)+(ln(次の比)-ln(比))*(問う年-年)/(次の年-年)) end 比,
    case when 問う年<初め then 初め-問う年 when 次の年 is null then 問う年-年 else least(問う年-年,次の年-問う年) end 離れ
    from 県節 where 年<=問う年 and (次の年>問う年 or 次の年 is null) or 問う年<初め and 年=初め),
推定 as(
    select b.何,b.地域コード,b.総数,b.下 人の下,b.上 人の上,
        n.値*b.基/n.基*k.比*case when b.地域コード like '%000' then 1 else exp((ln(s.比)-ln(ks.比))*出来事.弱める(abs(問う年-s.真ん中)-2)) end 値,
        case when b.地域コード like '%000' then k.離れ else abs(問う年-s.真ん中) end 離れ,n.下幅,n.上幅,n.外,n.資料がない
    from 基 b join 国の答 n using(何) join 出来事.らしさ s on s.何=b.何 and s.地域コード=b.地域コード and s.端=case when 問う年<2018 then '前' else '後' end
        join 出来事.らしさ ks on ks.何=b.何 and ks.端=s.端 and ks.地域コード=left(b.地域コード,2)||'000' join 県の比 k on k.何=b.何 and k.県=left(b.地域コード,2)||'000' where b.地域コード<>'00000'),
-- 県の和は日本全体に、市町村の和は県に合わせる。封印した市のある県は、分かる市の分だけ合わせる。
県 as(
    select e.* replace(coalesce(c.値,e.値*(n.値-coalesce(sum(c.値) over(partition by e.何),0))/sum(e.値) filter(c.値 is null) over(partition by e.何)) as 値) from 推定 e join 国の答 n using(何)
        left join 出来事.数えた c on c.何=e.何 and c.年=問う年 and c.地域コード=e.地域コード where e.地域コード like '%000'),
市 as(select e.* replace(e.値*k.値/sum(e.値) over(partition by e.何,left(e.地域コード,2))*sum(b.基) over(partition by e.何,left(e.地域コード,2))/kb.基 as 値) from 推定 e join 県 k on k.何=e.何 and k.地域コード=left(e.地域コード,2)||'000' join 基 b on b.何=e.何 and b.地域コード=e.地域コード join 基 kb on kb.何=e.何 and kb.地域コード=k.地域コード where e.地域コード not like '%000'),
答 as(
    select a.何,a.地域コード,a.値,
        sqrt(pow(w.下,2)+case when a.離れ>17 then pow(f.下,2) else 0 end+pow(a.下幅,2)+pow(ln(greatest(a.総数,1)/greatest(least(a.人の下,a.総数),1)),2)) 下,
        sqrt(pow(w.上,2)+case when a.離れ>17 then pow(f.上,2) else 0 end+pow(a.上幅,2)+pow(ln(greatest(a.人の上,a.総数,1)/greatest(a.総数,1)),2)) 上,a.外,a.資料がない,a.離れ
    from (from 県 union all from 市) a left join 出来事.幅 w on w.何=a.何 and w.県か=(a.地域コード like '%000') and w.級=greatest(出来事.級(a.値),case when a.地域コード like '%000' then 2 else 0 end) and w.離れ=case when a.離れ<8 then 5 when a.離れ<13 then 10 else 15 end left join 出来事.遠い幅 f on f.何=a.何 and f.離れ=出来事.遠い(a.離れ)
    union all select 何,'00000',値,下幅,上幅,外,資料がない,0 from 国の答)
select a.地域コード,g.地域名,問う年::integer 年,a.何,
    case when c.値 is not null then c.値 else round(a.値) end::bigint 値,
    case when c.値 is not null then c.値 else greatest(0,round((a.値+0.5)*exp(-a.下-case when a.資料がない then 0.2 else 0 end)-0.5)) end::bigint 下,
    -- 1944 年から 1946 年は戦災で資料がない。亡くなった人は、前後の年の 2 倍までありえたと置く［仮定］。
    case when c.値 is not null then c.値 else round((a.値+0.5)*exp(a.上+case when a.資料がない and a.何='死亡' then ln(2) when a.資料がない then 0.2 else 0 end)-0.5) end::bigint 上,
    case when c.値 is not null then '元の値' when a.外>0 and 問う年>出来事.最後の年() then '見通し' when a.離れ<=20 then '近い材料' else '遠い材料' end 段,
    case when c.値 is not null then '公式の件数' when a.資料がない then '戦災で資料のない年。前後の年の間を直線でつないだ' when 問う年>出来事.最後の年() then (出来事.最後の年()-4)||' 年から '||出来事.最後の年()||' 年の率のまま。人口は見通し' when 問う年<1899 then '1899 年から 1903 年の率のまま。人口は復元' when a.地域コード='00000' then '公式の件数に、沖縄県の分を足した' when a.地域コード like '%000' then '前後の公式の年の県らしさで、日本全体の件数を分けた' else '県の件数を、市町村の人口と、近い 5 年の地域らしさで分けた' end 方法
from 答 a join 必ず.地域の名 g using(地域コード) left join 出来事.数えた c on c.何=a.何 and c.年=問う年 and c.地域コード=a.地域コード and not(a.地域コード='00000' and 問う年 between 1947 and 1972);

-- 男と女の寿命は、公式の生命表のある 2010 年から 2020 年だけ答える。ほかの年は、男女を合わせて答える。
create macro 出来事.その年の寿命(問う年) as table
with 節 as(select least(2020,greatest(2010,問う年-((問う年%5)+5)%5)) 前,least(2020,greatest(2010,case when 問う年%5=0 then 問う年 else 問う年-問う年%5+5 end)) 後,greatest(2010-問う年,問う年-2020,0) 外),
国 as(select x.年 甲,x.寿命 甲の値,y.年 乙,y.寿命 乙の値 from (select max(年) 年,arg_max(寿命,年) 寿命 from 出来事.国の寿命 where 年<=問う年) x cross join (select min(年) 年,arg_min(寿命,年) 寿命 from 出来事.国の寿命 where 年>=問う年) y),
国の値 as(select coalesce(case when 甲=乙 or 乙 is null then 甲の値 else 甲の値+(乙の値-甲の値)*(問う年-甲)/(乙-甲) end,乙の値) 値,
    -- 昔ほど、寿命の材料が少ない。その幅［仮定］。
    case when 問う年<1870 then 7 when 問う年<1920 then 4 when 問う年 between 1937 and 1946 then 12 when 問う年<1950 then 2 when 問う年<=2023 then 0.5 else 0.5+0.05*(問う年-2023) end 幅 from 国),
代わり as(select g.地域コード,g.地域名,性,s.前,s.後,s.外 from 必ず.地域の名 g cross join 節 s cross join (select unnest(['男','女','総数']) 性) where s.外=0 or 性='総数'),
差 as(
    select t.*,a.値 甲,b.値 乙,coalesce(a.差,ka.差) 甲差,coalesce(b.差,kb.差) 乙差,a.値 is null or b.値 is null 借りた,na.値 国甲,nb.値 国乙
    from 代わり t left join 出来事.寿命 a on a.年=t.前 and a.地域コード=t.地域コード and a.性=t.性 left join 出来事.寿命 b on b.年=t.後 and b.地域コード=t.地域コード and b.性=t.性
        join 出来事.寿命 ka on ka.年=t.前 and ka.地域コード=left(t.地域コード,2)||'000' and ka.性=t.性 join 出来事.寿命 kb on kb.年=t.後 and kb.地域コード=left(t.地域コード,2)||'000' and kb.性=t.性
        join 出来事.寿命 na on na.年=t.前 and na.地域コード='00000' and na.性=t.性 join 出来事.寿命 nb on nb.年=t.後 and nb.地域コード='00000' and nb.性=t.性),
値 as(
    select d.*,w.下,w.上,n.幅,case when d.外=0 and d.前=d.後 then d.国甲+d.甲差 when d.外=0 then d.国甲+d.甲差+(d.国乙+d.乙差-d.国甲-d.甲差)*(問う年-d.前)/(d.後-d.前) else n.値+d.甲差*出来事.弱める(d.外) end 値
    from 差 d cross join 国の値 n left join 出来事.寿命の幅 w on w.性=d.性 and w.県か=(d.地域コード like '%000') and w.離れ=case when d.外=0 and not d.借りた then 5 else 10 end)
select 地域コード,地域名,問う年::integer 年,'寿命（'||replace(性,'総数','男女の平均')||'）' 何,round(値,1) 値,
    round(case when 外=0 and 前=後 and not 借りた then 値 when 地域コード='00000' then 値-case when 外=0 then 0.2 else 幅 end else 値-sqrt(pow(下*sqrt(greatest(1,外/10)),2)+case when 外=0 then 0 else 幅*幅 end) end,1) 下,
    round(case when 外=0 and 前=後 and not 借りた then 値 when 地域コード='00000' then 値+case when 外=0 then 0.2 else 幅 end else 値+sqrt(pow(上*sqrt(greatest(1,外/10)),2)+case when 外=0 then 0 else 幅*幅 end) end,1) 上,
    case when 外=0 and 前=後 and not 借りた and 性='総数' then '計算した値' when 外=0 and 前=後 and not 借りた then '元の値' when 外>0 and 問う年>2020 then '見通し' when 外<=20 then '近い材料' else '遠い材料' end 段,
    case when 外=0 and 前=後 and not 借りた and 性='総数' then '公式の生命表の、男と女の真ん中' when 外=0 and 前=後 and not 借りた then '公式の生命表' when 外=0 and 前=後 then '市町村の表がないので、県の表を借りた' when 外=0 then '前後の生命表の間を直線でつないだ' else '日本全体の寿命に、一番近い生命表での地域の差を、弱めながら足した' end 方法
from 値;

create macro 必ず.印の前の出来事(問う地域,問う年) as table
with 合う as(select 地域コード from 必ず.地域の名 where 地域コード=問う地域 or 地域名=問う地域 or 地域コード='00000' and 問う地域 in('JPN','Japan','全国')),
出た as(select 地域コード,地域名,年,何,値::double 値,下::double 下,上::double 上,段,方法 from 出来事.その年(問う年) where 地域コード in(select 地域コード from 合う) and 問う年 between 1872 and 2100
    union all select * from 出来事.その年の寿命(問う年) where 地域コード in(select 地域コード from 合う) and 問う年<=2100)
from (from 出た union all
select 問う地域,問う地域,問う年::integer,'全部',null,null,null,case when exists(from 封印した名 where 名=問う地域) then '封印している' else '材料がない' end,
    case when exists(from 封印した名 where 名=問う地域) then '最後の採点まで中を見ない市なので、値を返さない' when not exists(from 合う) then '出来事を答えられるのは、日本の全国、県、市町村だけ' else '答えられるのは 2100 年まで' end
where not exists(from 出た)) order by 地域コード,list_position(['出生','死亡','結婚','離婚'],何),何;

-- 検算。2005 年 2 月に山口村が長野県から岐阜県へ移ったので、2005 年のこの 2 県は、どちらの範囲で数えたかで件数が違う。今の範囲の方を使う。
create view 出来事.止まる理由 as
select '出来事: 県の件数が、2 つの公式の表で違う所が '||count(*)||' ある' 内容 from 出来事.元 a join 出来事.元 b using(何,年,地域コード) where a.資料 like '%\_県' escape '\' and (b.資料 like '%総覧%' or b.資料 like '%のすがた%') and a.値<>b.値 and not(年=2005 and 地域コード in('20000','21000')) having count(*)>0
union all select '出来事: 日本全体の寿命が、1950 年から 2023 年までそろっていない' where (select count(*) from 出来事.国の寿命 where 年 between 1950 and 2023)<>74
union all select '出来事: '||何||' '||年||' 年に、市の和が県と違う県が '||count(*)||' ある' 内容 from (
    select c.何,c.年,left(c.地域コード,2) 県,sum(c.値) 和,any_value(k.値) 県の値 from 出来事.数えた c join 出来事.数えた k on k.何=c.何 and k.年=c.年 and k.地域コード=left(c.地域コード,2)||'000' where c.地域コード not like '%000' and left(c.地域コード,2)<>'23' group by all) where 和<>県の値 and not(年<2010 and abs(和-県の値)<=case when 県='19' then 県の値*0.005 else 1 end) group by 何,年
union all select '出来事: '||何||' '||年||' 年に、県の和が全国と 0.5% より多く違う' from (select 何,年,sum(値) filter(地域コード<>'00000') 和,max(値) filter(地域コード='00000') 国 from 出来事.数えた where 地域コード like '%000' and 年>=2004 group by all) where 和 is null or 国 is null or abs(和/国-1)>0.005
union all select '出来事: 地域らしさのない地域が '||count(*)||' ある' from (select 地域コード from 必ず.地域の名 except select 地域コード from 出来事.らしさ where 端='前') having count(*)>0
union all select '出来事: 寿命の差のない県がある' where (select count(*) from 出来事.寿命 where 地域コード like '%000')<>48*9;
