-- 1920 年より前の、県の中の市の分かれ方。明治の町の人口が分かる市は、町の分に本当の値を使い、残りの範囲は、県の中の町でない人の増え方に合わせる。
-- 年末の調べは、次の年の初めの値として扱う。1920 年の町の人口は、今の市の範囲の人口を超えないように縮める。
create table 必ず.市の1920年 as select 地域コード,substr(地域コード,1,2)||'000' 県,値 from 必ず.支点 where 年=1920 and 性='総数' and 年齢='総数' and 地域コード not like '%000';
create table 必ず.明治の県 as
with 節 as(select 地域コード,年,割合,lead(年) over w 次,lead(割合) over w 次の割合 from 必ず.昔の節 where 年>=1873 and 地域コード like '%000' window w as(partition by 地域コード order by 年))
select 地域コード,k.年,k.値*(割合+(次の割合-割合)*(k.年-節.年)/(次-節.年)) 人 from 節 join 必ず.国の人口 k on k.国='JPN' and k.年>=節.年 and k.年<次
union all select 地域コード,1920,値 from 必ず.支点 where 年=1920 and 性='総数' and 年齢='総数' and 地域コード like '%000' and 地域コード<>'00000';
-- 県の人口の中の、町の割合。
create table 必ず.町の節 as
with 縮める as(select t.地域コード,least(1,a.値/t.人) 倍 from 必ず.明治の町 t join 必ず.市の1920年 a using(地域コード) where t.年=1920),
町 as(select t.地域コード,case when t.年 between 1880 and 1919 then t.年+1 else t.年 end 年,t.人*z.倍 人 from 必ず.明治の町 t join 縮める z using(地域コード))
select 町.地域コード,町.年,町.人,町.人/p.人 割合 from 町 join 必ず.明治の県 p on p.年=町.年 and p.地域コード=substr(町.地域コード,1,2)||'000';

-- その年の、市の範囲の、県の中の割合。「倍」は、1920 年の割合の何倍か。「町の分」は、町の人の割合。初めの調べより前の町は、初めの調べの割合のままにする。
create macro 必ず.昔の市の割合(問う年) as table
with 初め as(select 地域コード,min(年) 年 from 必ず.町の節 group by 1),
使う as(select 地域コード,greatest(年,問う年) 年 from 初め),
前 as(select u.地域コード,max(n.年) 年,arg_max(n.割合,n.年) 割合 from 使う u join 必ず.町の節 n on n.地域コード=u.地域コード and n.年<=u.年 group by 1),
後 as(select u.地域コード,min(n.年) 年,arg_min(n.割合,n.年) 割合 from 使う u join 必ず.町の節 n on n.地域コード=u.地域コード and n.年>=u.年 group by 1),
町 as(select 地域コード,case when 後.年=前.年 then 前.割合 else 前.割合+(後.割合-前.割合)*(u.年-前.年)/(後.年-前.年) end 割合,t.割合 今の割合 from 使う u join 前 using(地域コード) join 後 using(地域コード) join 必ず.町の節 t using(地域コード) where t.年=1920),
-- 県の中の、町でない人の割合が、1920 年の何倍か。
残り as(select substr(地域コード,1,2)||'000' 県,(1-sum(割合))/(1-sum(今の割合)) 倍 from 町 group by 1),
市 as(select a.地域コード,a.県,a.値/p.値 今,coalesce(町.割合,0) 町の割合,coalesce(町.今の割合,0) 町の今 from 必ず.市の1920年 a join 必ず.支点 p on p.地域コード=a.県 and p.年=1920 and p.性='総数' and p.年齢='総数' left join 町 on 町.地域コード=a.地域コード),
出た as(select 地域コード,今,町の割合,町の割合+(今-町の今)*coalesce(残り.倍,1) 割合 from 市 left join 残り using(県))
select 地域コード,割合/今 倍,町の割合/割合 町の分,町の割合>0 町がある from 出た where 今>0;

-- 町の割合を 1 つ抜いて、前後から当てた時の外れ。町の範囲が広がった年の飛びも、外れに入る。
create table 必ず.町の試し as
with 並び as(select *,lag(年) over w 前,lag(割合) over w 前の割合,lead(年) over w 後,lead(割合) over w 後の割合 from 必ず.町の節 where 年 in(1873,1890,1899,1909,1920) window w as(partition by 地域コード order by 年))
select 地域コード,年,'前後から' 種類,ln(割合/(前の割合+(後の割合-前の割合)*(年-前)/(後-前))) 比 from 並び where 前 is not null and 後 is not null
-- 1920 年の県の中の割合を、そのまま昔に使った時の外れ。前の作りの成績である。
union all select n.地域コード,n.年,'1920年のまま',ln(n.割合/t.割合) from 必ず.町の節 n join 必ず.町の節 t using(地域コード) where t.年=1920 and n.年 in(1873,1890,1899,1909);
create table 必ず.町の幅 as select quantile_cont(比,0.05) 下,quantile_cont(比,0.95) 上 from 必ず.町の試し where 種類='前後から';

create view 必ず.昔の市の止まる理由 as
select '昔の市: 町の人が県の 9 割を超える県がある' 内容 where exists(select 1 from 必ず.町の節 group by substr(地域コード,1,2),年 having sum(割合)>0.9)
union all select '昔の市: '||年||' 年に、割合が 0 以下の市がある' from (select 1 年,* from 必ず.昔の市の割合(1) union all select 1890,* from 必ず.昔の市の割合(1890)) where not 倍>0 group by 年;
