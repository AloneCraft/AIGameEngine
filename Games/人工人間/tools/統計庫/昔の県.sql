-- 1920 年より前の、県と旧国の、全国に占める割合。
-- 1873 年からは、1920 年の県の境にそろえた戸籍の人口と警察の調べ。1846 年までは、幕府の調査と、鬼頭宏の推計を、1873 年の県と旧国のつながりで今の県へ移す。
-- 年末の調べは、次の年の初めの値として扱う。

-- 琉球の割合は、琉球だけの調べを、その年の全国の人口で割る。調べのない年は前後の間を取り、1632 年より前は 1632 年のまま。
create macro 必ず.琉球の割合(問う年) as (
    with 節 as(select s.年,s.人/k.値 割合 from 必ず.昔の調査 s join 必ず.国の人口 k on k.国='JPN' and k.年=s.年 where s.種類='琉球の調査'),
    端 as(select arg_max(年,年) filter(年<=greatest(問う年,1632)) 前,arg_max(割合,年) filter(年<=greatest(問う年,1632)) 前の割合,arg_min(年,年) filter(年>=greatest(問う年,1632)) 後,arg_min(割合,年) filter(年>=greatest(問う年,1632)) 後の割合 from 節)
    select case when 後 is null or 後=前 then 前の割合 else 前の割合+(後の割合-前の割合)*(greatest(問う年,1632)-前)/(後-前) end from 端);

create table 必ず.旧国の節 as
with 国 as(select distinct 旧国,地方 from 必ず.県と旧国 where 旧国<>'琉球'),
地方の割合 as(select 名 地方,年,人/sum(人) over(partition by 年) 割合 from 必ず.昔の調査 where 種類='地方の推計'),
中 as(
    select 国.旧国,国.地方,s.年,s.人/sum(s.人) over(partition by 国.地方,s.年) 割合 from 国 join 必ず.昔の調査 s on s.名=国.旧国
    where s.種類='旧国の調査' and s.年<=1846 or s.種類='旧国の推計' and s.年 in(725,1600)),
-- 1650 年と 1700 年は、地方の推計しかない。地方の中の割合は、1600 年と 1721 年の間を取る。200 年の地方の中は、725 年の割合を使う。
中の全部 as(
    from 中 where 年>=1600
    union all select a.旧国,a.地方,y.年,a.割合+(b.割合-a.割合)*(y.年-1600)/121 from 中 a join 中 b using(旧国,地方),(values(1650),(1700)) y(年) where a.年=1600 and b.年=1721
    union all select 旧国,地方,200,割合 from 中 where 年=725),
重ねた as(
    select c.旧国,c.年,c.割合*r.割合 割合 from 中の全部 c join 地方の割合 r using(地方,年)
    union all select 名,年,人/sum(人) over(partition by 年) from 必ず.昔の調査 where 種類='旧国の推計' and 年<1600),
-- 蝦夷地の推計は 1600 年からしかない。それより前は、1600 年の割合のままとする。
蝦夷も as(from 重ねた union all select '蝦夷',年,(select 割合 from 重ねた where 旧国='蝦夷' and 年=1600) from (select distinct 年 from 重ねた where 年<1600)),
琉球も as(select 旧国,年,割合*(1-必ず.琉球の割合(年)) 割合 from 蝦夷も union all select '琉球',年,必ず.琉球の割合(年) from (select distinct 年 from 蝦夷も))
select 旧国,年,割合/sum(割合) over(partition by 年) 割合 from 琉球も;

create table 必ず.昔の節 as
with つなぐ as(select 地域コード,旧国,"1873年の人" 人,"1873年の人"/sum("1873年の人") over(partition by 地域コード) 県の中,"1873年の人"/sum("1873年の人") over(partition by 旧国) 国の中 from 必ず.県と旧国),
県 as(
    select c.地域コード,case when s.年 in(1893,1908,1913) then s.年+1 else s.年 end 年,s.人/sum(s.人) over(partition by s.年) 割合 from 必ず.昔の調査 s join (select distinct 地域コード,当時の県 from 必ず.県と旧国) c on c.当時の県=s.名 where s.種類='県の調査' and s.年<1920
    union all select 地域コード,年,値/sum(値) over() from 必ず.県の人口の材料 where 年=1920
    union all select t.地域コード,k.年,sum(k.割合*t.国の中) from つなぐ t join 必ず.旧国の節 k using(旧国) group by all)
select 地域コード,年,割合 from 県
union all select '旧国-'||旧国,年,割合 from 必ず.旧国の節
union all select '旧国-'||t.旧国,h.年,sum(h.割合*t.県の中) from つなぐ t join 県 h using(地域コード) where h.年>=1873 group by all;

-- 割合の幅の材料。
create table 必ず.昔の試し as
with 並び as(select *,lag(年) over w 前,lag(割合) over w 前の割合,lead(年) over w 後,lead(割合) over w 後の割合 from 必ず.昔の節 window w as(partition by 地域コード order by 年)),
抜く as(select 地域コード,年,ln(割合/(前の割合+(後の割合-前の割合)*(年-前)/(後-前))) 比 from 並び where 前 is not null and 後 is not null),
推計 as(select 名,種類,人/sum(人) over(partition by 種類) 割合 from 必ず.昔の調査 where 年=800 and 種類 in('旧国の推計','別の人の推計') and 名<>'加賀' and 名<>'越前')
select '明治の調べを1つ抜く' 種類,地域コード,比 from 抜く where 年 between 1880 and 1919 and 地域コード not like '旧国%'
union all select '古代の推計を1つ抜く',地域コード,比 from 抜く where 年 in(800,900,1150) and 地域コード like '旧国%'
union all select '幕府の調査と戸籍',a.地域コード,ln(b.割合/a.割合) from 必ず.昔の節 a join 必ず.昔の節 b using(地域コード) where a.年=1846 and b.年=1873 and a.地域コード like '旧国%'
union all select '古代の2人の推計',a.名,ln(b.割合/a.割合) from 推計 a join 推計 b using(名) where a.種類='旧国の推計' and b.種類='別の人の推計'
union all select '200年から725年への動き',a.地域コード,ln(b.割合/a.割合) from 必ず.昔の節 a join 必ず.昔の節 b using(地域コード) where a.年=200 and b.年=725 and a.地域コード like '旧国%';
create table 必ず.昔の試しの幅 as select 種類,count(*) 数,least(0,quantile_cont(比,0.05)) 下,greatest(0,quantile_cont(比,0.95)) 上,median(abs(exp(比)-1)) 外れの真ん中 from 必ず.昔の試し group by 1;

-- 時期ごとに、使う幅を二乗して足して平方根にする。初めの年から、終わりの年まで。
create table 必ず.昔の時期の幅 as
with 使う(初め,終わり,種類) as(values
    (1873,1919,'明治の調べを1つ抜く'),
    (1600,1872,'幕府の調査と戸籍'),
    (725,1599,'古代の2人の推計'),(725,1599,'古代の推計を1つ抜く'),
    (1,724,'古代の2人の推計'),(1,724,'200年から725年への動き'))
select 初め,終わり,-sqrt(sum(w.下*w.下)) 下,sqrt(sum(w.上*w.上)) 上 from 使う join 必ず.昔の試しの幅 w using(種類) group by all;

-- 1920 年までの、県と旧国の割合。200 年より前は 200 年のまま。
create macro 必ず.昔の割合(問う年) as table
with 前 as(select 地域コード,max(年) 年,arg_max(割合,年) 割合 from 必ず.昔の節 where 年<=greatest(問う年,200) group by 1),
後 as(select 地域コード,min(年) 年,arg_min(割合,年) 割合 from 必ず.昔の節 where 年>=greatest(問う年,200) group by 1)
select 地域コード,case when 後.年=前.年 then 前.割合 else 前.割合+(後.割合-前.割合)*(greatest(問う年,200)-前.年)/(後.年-前.年) end 割合,coalesce(w.下,0) 下,coalesce(w.上,0) 上,
    case when 問う年<1873 and 地域コード in('47000','旧国-琉球') then '琉球の人口の調べ（1632 年から 1852 年）' when 問う年>=1873 then '1873 年からの戸籍と警察の調べ' when 問う年>1846 then '1846 年の幕府の調査と、1873 年の戸籍の間' when 問う年>=1721 then '幕府の調査と、鬼頭宏の地方ごとの推計' else '鬼頭宏の推計' end 元
from 前 join 後 using(地域コード) left join 必ず.昔の時期の幅 w on 問う年 between w.初め and w.終わり;

-- 旧国の答え。1919 年まで。1920 年からは国勢調査で答えられるので、旧国では答えない。
create macro 必ず.その年の旧国(問う年) as table
select h.地域コード,substr(h.地域コード,4)||'国' 地域名,問う年::integer 年,'総数' 性,'総数' 年齢,round(k.値*h.割合)::bigint 値,
    round(k.値*h.割合*exp(-sqrt(pow(ln(k.値/k.下),2)+pow(h.下,2))))::bigint 下,round(k.値*h.割合*exp(sqrt(pow(ln(k.上/k.値),2)+pow(h.上,2))))::bigint 上,
    case when 問う年>=1873 then '近い材料' else '遠い材料' end 段,h.元||'から求めた割合を、その年の全国の人口に掛けた。全国は、'||k.方法 方法
from 必ず.昔の割合(問う年) h join 必ず.国の人口 k on k.国='JPN' and k.年=問う年 where h.地域コード like '旧国-%' and h.地域コード<>'旧国-琉球' and 問う年<1920;

create view 必ず.昔の止まる理由 as
select '昔の県: '||年||' 年の'||case when 地域コード like '旧国%' then '旧国' else '県' end||'の割合の和が 1 でない' 内容 from 必ず.昔の節 group by 年,地域コード like '旧国%' having abs(sum(割合)-1)>1e-9
union all select '昔の県: '||年||' 年の数が足りない' from 必ず.昔の節 group by 年,地域コード like '旧国%' having count(*)<>case when 地域コード like '旧国%' then 70 else 47 end
union all select '昔の県: 1600 年の'||地方||'の推計が、旧国の和と違う' from (select k.地方,sum(s.人) 和 from (select distinct 旧国,地方 from 必ず.県と旧国) k join 必ず.昔の調査 s on s.名=k.旧国 and s.種類='旧国の推計' and s.年=1600 group by 1) a join 必ず.昔の調査 r on r.名=a.地方 and r.種類='地方の推計' and r.年=1600 where a.和<>r.人
union all select '昔の県: 1920 年の'||s.名||'が国勢調査と違う' from 必ず.昔の調査 s join (select distinct 地域コード,当時の県 from 必ず.県と旧国) c on c.当時の県=s.名 join 必ず.県の人口の材料 m on m.地域コード=c.地域コード and m.年=1920 where s.種類='県の調査' and s.年=1920 and s.人<>m.値
union all select '昔の県: '||c.当時の県||'の 1873 年の人が、旧国の和と違う' from (select 地域コード,当時の県,sum("1873年の人") 和 from 必ず.県と旧国 group by all) c join 必ず.昔の調査 s on s.名=c.当時の県 and s.種類='県の調査' and s.年=1873 where abs(s.人-c.和)>2;
