-- どの答えが、どの資料から来たか。値の入った元の表から作るので、使っていない資料は出てこない。
create table 出典.載る(問い varchar,年 integer,地域コード varchar,資料 varchar);
insert into 出典.載る
-- 日本の人口。県の人口の合計が、日本全体の人口になる。
with 県 as(select distinct 年,地域コード,資料 from 長い年.値 where 資料='国勢調査1920から2020_年齢5歳_県' and 段='都道府県'),
昔の調査 as(
    select distinct case when 種類='県の調査' and 年 in(1893,1908,1913) then 年+1 else 年 end 年,種類,名,
        r.資料
    from 必ず.昔の調査 s join 出典.資料 r on r.場所 like '%oldid='||s.記事の版 where 種類<>'別の人の推計'),
旧国 as(select s.年,k.地域コード,k.旧国,s.資料 from 昔の調査 s join 必ず.県と旧国 k on s.種類 like '旧国%' and s.名=k.旧国 or s.種類='地方の推計' and s.名=k.地方 or s.種類='琉球の調査' and k.旧国='琉球' where s.年<1873),
日本の復元 as(select distinct 資料 種類,年 from 必ず.国の復元 where 国='JPN')
select '人口',年,地域コード,資料 from 県
union select distinct '人口',年,'00000',資料 from 県
union select distinct '人口',v.年,k.地域コード,v.資料 from 長い年.値 v join 必ず.つながり k on k.年=v.年 and k.昔のコード=v.地域コード where v.資料 like '%年齢3区分%'
-- 紙の本は 2 冊か 3 冊に分かれていて、どの県がどの冊かは控えていない。同じ年の本を全部示す。
union select distinct '人口',v.年,v.地域コード,r.資料 from 必ず.市の人口の材料 v join 長い年.紙の表 p on p.使う and p.年=v.年 and p.地域コード=v.昔のコード join 出典.資料 r on r.資料 like '国勢調査'||p.本の年||'\_紙の表\_市区町村の人口%' escape '\' where v.年<1980 and v.値 is not null
union select distinct '人口',年,地域コード,'写し_国勢調査以前の日本の人口統計' from 必ず.明治の町
union select '人口',年,地域コード,'写し_国勢調査1970_当時の市の人口' from 出典.大きな市
union select '人口',s.年,k.地域コード,s.資料 from 昔の調査 s join (select distinct 地域コード,当時の県 from 必ず.県と旧国) k on k.当時の県=s.名 where s.種類='県の調査' and s.年<1920
union select '人口',年,地域コード,資料 from 旧国
union select '人口',年,'旧国-'||旧国,資料 from 旧国
union select '人口',年,'00000',case 種類 when 'マディソン' then 'マディソン2023_人口と1人あたりの経済' when 'クリオ' then 'クリオインフラ_国の人口1500から2000' when '統計年鑑' then '日本統計年鑑_人口の推移1872から1920' else '国連_世界人口推計2024_年齢5歳' end from 日本の復元 where 年<1920 or 年>2020
-- 世界の国と州。
union select distinct '人口',年,国,case 資料 when 'マディソン' then 'マディソン2023_人口と1人あたりの経済' when 'クリオ' then 'クリオインフラ_国の人口1500から2000' when '統計年鑑' then '日本統計年鑑_人口の推移1872から1920' else '国連_世界人口推計2024_指標' end from 必ず.国の復元 where 国<>'JPN'
union select distinct '年齢の形',年,国,'国連_世界人口推計2024_年齢5歳' from 必ず.国の年齢 where 国<>'JPN'
union select '州の割合',n.年,n.記号,r.資料 from 必ず.州の節 n join (values('アメリカ','アメリカの州の人口1900から2025'),('中国','中国の省の人口1920から2009'),('格子','コントゥール_人口の格子2023_3km'),('格子','自然地球_州と県の境界')) r(元,資料) using(元)
-- 産業、配偶関係、学歴。
union select distinct e.問い,e.年,m.市のコード,e.資料 from 内訳.元 e join 内訳.今へ k on k.区域の日=e.区域の日 and k.コード=e.地域コード join 地域.市にまとめる m on m.コード=k.今のコード where e.地域コード not like '%000'
union select distinct 問い,年,地域コード,資料 from 内訳.元 where 地域コード like '%000'
union select distinct 問い,年,'00000',資料 from 内訳.元 where 資料='国勢調査1950から2020_労働力状態_県'
union select '配偶関係',年,'00000',資料 from (select distinct 年,資料 from 長い年.値 where 資料='国勢調査1920から2020_配偶関係_全国' and 年<2020)
union select q.問い,2020,g.コード,q.資料 from 地域.市区町村 g,(values('産業','国勢調査2020_年齢と産業'),('産業','国勢調査2020_年齢と働いているか'),('配偶関係','国勢調査2020_年齢と配偶関係'),('学歴','国勢調査2020_年齢と学歴')) q(問い,資料) where g.段<>'区' and exists(from 値 v where v.資料=q.資料 and v.地域コード=g.コード)
-- 出来事、寿命、世帯、所得。
union select distinct n.問い,e.年,m.市のコード,e.資料 from 出来事.元 e join 出典.何の問い n using(何) join 出来事.今へ k on k.資料=e.資料 and k.コード=e.地域コード join 地域.市にまとめる m on m.コード=k.今のコード where e.地域コード not like '%000'
union select distinct n.問い,e.年,e.地域コード,e.資料 from 出来事.元 e join 出典.何の問い n using(何) where e.地域コード like '%000'
-- 日本全体の世帯と所得は、県の合計。
union select distinct n.問い,e.年,'00000',e.資料 from 出来事.元 e join 出典.何の問い n using(何) where e.地域コード like '%000' and n.問い in('世帯','1人の世帯','核家族の世帯','所得')
union select '寿命',年,'00000','国連_世界人口推計2024_指標' from 出来事.国の寿命 where 年>=1950 and 年 not in(select 年 from 出来事.元 where 何 like '寿命%');
delete from 出典.載る where 地域コード not like '旧国-%' and 地域コード not in(select 地域コード from 必ず.地域の名 union all select 国 from 国の番号 union all select 'WLD' union all select 記号 from 必ず.州);

-- 直した値が、今のどの地域に入るか。県の値は日本全体にも入る。
create table 訂正.地域 as
select distinct t.番号,t.資料,t.年,m.市のコード 地域コード from 訂正.一覧 t join (select 年,コード,今のコード from 地域.今へ union all select year(区域の日::date),コード,今のコード from 内訳.今へ union all select t.年,k.コード,k.今のコード from 出来事.今へ k join 訂正.一覧 t on t.資料=k.資料) k on k.年=t.年 and k.コード=t.地域コード join 地域.市にまとめる m on m.コード=k.今のコード
union select 番号,資料,年,地域コード from 訂正.一覧
union select 番号,資料,年,'00000' from 訂正.一覧 where 地域コード like '%000' or 地域コード in('JPN','392');
-- 直す前と後で、答えの材料が変わった所。直した値がなければ空のまま。
create table 訂正.効いた(問い varchar,年 integer,地域コード varchar,項目 varchar,小項目 varchar,前の値 double);

-- 出典の窓口。その年の表があればその表、なければすぐ前とすぐ後の年の表を示す。その地域の表だけで足りない時は、上の地域の表も示す。
create macro 必ず.出典を答える(問う地域,問う年) as table
with 合う as(from 必ず.合う地域(問う地域) where 地域コード not in(select 名 from 封印した名)),
範囲 as(
    select 地域コード,'この地域' 範囲,1 順 from 合う
    union all select left(地域コード,2)||'000','この県の全体',2 from 合う where 地域コード similar to '\d{5}' and 地域コード not like '%000'
    union all select '00000','日本全体',3 from 合う where (地域コード similar to '\d{5}' or 地域コード like '旧国-%') and 地域コード<>'00000'
    union all select 国,'この国の全体',3 from 必ず.州 join 合う on 記号=合う.地域コード),
近い as(select 問い,範囲,順,地域コード,max(年) filter(年<=問う年) 前,min(年) filter(年>=問う年) 後 from 出典.載る join 範囲 using(地域コード) group by all),
-- その地域の、その年の表があれば、上の地域の表は要らない。産業は、働いている人の割合を県の表で直すので、県の表も要る。
要る as(from 近い a where 順=1 or 問い in('産業','州の割合') or not exists(from 近い b where b.順=1 and b.問い=a.問い and b.前=問う年)),
出た as(select u.順,u.範囲,s.年,s.資料,string_agg(s.問い,'、' order by s.問い) 問い,u.地域コード from 要る u join 出典.載る s on s.地域コード=u.地域コード and s.問い=u.問い and s.年 in(u.前,u.後) group by all)
select o.範囲,o.年,o.問い,o.資料,r.調査,r.題,r.場所,r.取った日,r.指紋,(select string_agg(t.番号::varchar,'、' order by t.番号) from 訂正.地域 t where t.資料=o.資料 and t.年=o.年 and t.地域コード=o.地域コード) 訂正
from 出た o join 出典.資料 r using(資料) order by o.順,o.年,o.問い,o.資料;

-- 印を付ける窓口。直した値がそのまま答えになった所は「訂正した値」とし、直す前の値を書く。
create macro 訂正.印の段(段,前の値) as case when 前の値 is not null and 段 in('元の値','足し算','計算した値') then '訂正した値' else 段 end;
create macro 訂正.注(段,前の値,効く) as case when 効く is null then '' when 前の値 is not null and 段 in('元の値','足し算','計算した値') then '。表の値を直した。直す前は '||regexp_replace(format('{:,}',round(前の値,1)::decimal(18,1)),'\.0$','') else '。直した値を材料に使った' end;
create macro 必ず.答える(問う地域,問う年) as table
with 効 as(select 地域コード,項目,小項目,max(前の値) filter(年=問う年) 前の値,true 効く from 訂正.効いた where 問い='人口' and 年 in(greatest(1920,問う年-問う年%5),greatest(1920,問う年+(5-問う年%5)%5)) group by all)
select a.* replace(訂正.印の段(段,前の値) as 段,方法||訂正.注(段,前の値,効く) as 方法) from 必ず.印の前の答え(問う地域,問う年) a left join 効 on 効.地域コード=a.地域コード and 効.項目=a.性 and 効.小項目=a.年齢;
create macro 必ず.内訳を答える(問う地域,問う年) as table
with 効 as(select 問い,地域コード,項目 区分,max(前の値) filter(年=問う年) 前の値,true 効く from 訂正.効いた where 問い in('産業','配偶関係','学歴') and 年 in(least(2020,greatest(1920,問う年-問う年%5)),least(2020,greatest(1920,問う年+(5-問う年%5)%5))) group by all)
select a.* replace(訂正.印の段(段,前の値) as 段,方法||訂正.注(段,前の値,効く) as 方法) from 必ず.印の前の内訳(問う地域,問う年) a left join 効 using(問い,地域コード,区分) order by a.地域コード,a.問い,(select 順 from 内訳.区分 k where k.問い=a.問い and k.区分=a.区分);
create macro 必ず.出来事を答える(問う地域,問う年) as table
with 効 as(select 地域コード,項目 何,前の値,true 効く from 訂正.効いた where 問い='出来事' and 年=問う年)
select a.* replace(訂正.印の段(段,前の値) as 段,方法||訂正.注(段,前の値,効く) as 方法) from 必ず.印の前の出来事(問う地域,問う年) a left join 効 using(地域コード,何) order by a.地域コード,list_position(['出生','死亡','結婚','離婚'],何),何;
create macro 必ず.世帯と所得を答える(問う地域,問う年) as table
with 効 as(select 地域コード,何,case when 何 like '所得%' then null else 前の値 end 示す,前の値,true 効く from (select 地域コード,unnest(case when 項目='所得' then ['所得の高さ（全国を 100）','課税対象の所得（納税者 1 人、万円）'] else [項目] end) 何,前の値 from 訂正.効いた where 問い='世帯' and 年=問う年))
select a.* replace(訂正.印の段(段,前の値) as 段,方法||case when 示す is null and 効く then '。表の値を直した' else 訂正.注(段,前の値,効く) end as 方法) from 必ず.印の前の世帯(問う地域,問う年) a left join 効 using(地域コード,何) order by a.地域コード,list_position(['世帯','1人の世帯','核家族の世帯','課税対象の所得（納税者 1 人、万円）','所得の高さ（全国を 100）'],何);

-- 検算。元の値と書いた答えには、その年の、その地域の資料が必ずある。
create view 出典.止まる理由 as
select '出典: 帳簿にない資料 '||資料 内容 from (select distinct 資料 from 出典.載る) s where not exists(from 出典.資料 r where r.資料=s.資料)
union all select '出典: 取る先の分からない資料 '||資料 from 出典.資料 r where 場所 is null and exists(from 出典.載る s where s.資料=r.資料)
union all select '出典: 出典のない人口の元の値が '||count(*)||' ある' from (select distinct 年,地域コード from 必ず.支点 where 段 in('元の値','足し算','訂正した値')) p where not exists(from 出典.載る s where s.問い='人口' and s.年=p.年 and s.地域コード=p.地域コード) having count(*)>0
union all select '出典: 出典のない内訳の元の値が '||count(*)||' ある' from (select distinct 問い,年,地域コード from 内訳.支点 where 表) p where not exists(from 出典.載る s where s.問い=p.問い and s.年=p.年 and s.地域コード=p.地域コード) having count(*)>0
union all select '出典: 出典のない出来事が '||count(*)||' ある' from (select distinct 何 問い,年,地域コード from 出来事.数えた union select '寿命',年,地域コード from 出来事.寿命 union select 何,年,地域コード from 出来事.家の差 where 数えたか) p where not exists(from 出典.載る s where s.問い=p.問い and s.年=p.年 and s.地域コード=p.地域コード) having count(*)>0
union all select '出典: 出典のない国が '||count(*)||' ある' from (select distinct 国 from 必ず.国の人口 where 国<>'JPN') p where not exists(from 出典.載る s where s.問い='人口' and s.地域コード=p.国) having count(*)>0
union all select '出典: 封印した市がある' where exists(from 出典.載る join 封印した名 on 名=地域コード);
