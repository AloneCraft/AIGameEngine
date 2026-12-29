-- 幅。隠して当てた時に、本当の値が、当てた値の何倍だったかの、下から 5% と上から 5%。対数で持つ。
-- 離れが大きい所の幅は、近い所の幅より狭くしない。試した所より遠い離れには、離れの平方根で広げた幅を使う。
-- 男女と年齢の割合は、離れるほど際限なく動く物ではないので、試した一番遠い所の幅で止める。
create macro 必ず.国の級(人口) as case when 人口<1000000 then 0 when 人口<10000000 then 1 else 2 end;
create table 必ず.幅の観測 as
with 級 as(
    -- 市を昔へ伸ばす幅は 1965 年より前にだけ使うので、人の動きが激しかった 1975 年までを当てた試しだけで測る。全部の時代で測ると、狭くなりすぎる。
    select case when 種類='市の間の年' and 基の年<1980 then '市の間の年（1980年より前）' else 種類 end 種類,問い,case when 種類 like '市%' then case when 規模<10000 then 0 when 規模<100000 then 1 else 2 end when 種類 in('国を先へ','復元の違い','推計の違い','国を世界から昔へ') then 必ず.国の級(規模) else 0 end 規模の級,
        case when 種類 in('国を世界から昔へ','復元の違い') then 離れ+(50-離れ%50)%50 else 離れ end 離れ,比 from 必ず.試し where 種類<>'市を昔へ' or 基の年-離れ<=1975),
    -- 国の年齢の形を動かさない時の外れ。
国の形 as(select 国,年,coalesce(性,'総数') 性,coalesce(区分,9) 区分,sum(値) 値 from 必ず.国の年齢 where 年%5=0 and 年 between 1950 and 2020 group by 国,年,grouping sets((性),(区分),(性,区分),())),
国の割合 as(select a.*,a.値/t.値 割合 from 国の形 a join 国の形 t on t.国=a.国 and t.年=a.年 and t.性='総数' and t.区分=9 where not(a.性='総数' and a.区分=9)),
全部 as(from 級 union all
    select case when b.年>a.年 then '国の年齢を昔へ' else '国の年齢を先へ' end,case when a.区分=9 then '性' when a.性='総数' then '年齢' else '性と年齢' end,0,abs(a.年-b.年),a.割合/b.割合 from 国の割合 a join 国の割合 b on b.国=a.国 and b.性=a.性 and b.区分=a.区分 and b.年<>a.年),
分位 as(select 種類,問い,規模の級,離れ,count(*) 数,ln(quantile_cont(比,0.05)) 下,ln(quantile_cont(比,0.5)) 真ん中,ln(quantile_cont(比,0.95)) 上 from 全部 group by all)
select * exclude(下,上),min(least(下,0)) over w 下,max(greatest(上,0)) over w 上 from 分位 window w as(partition by 種類,問い,規模の級 order by 離れ);

-- 戦前へ伸ばす幅は、戦前の大きな市での試しと、戦後の試しの、広いほうを使う。戦前の試しは大きな市にしかないので、どの大きさの市にも同じ物を使う。
create temp table 戦前 as
select o.問い,o.規模の級,o.離れ,o.数,o.真ん中,least(o.下,m.下) 下,greatest(o.上,m.上) 上 from 必ず.幅の観測 o,(select 離れ 戦前の離れ,min(下) 下,max(上) 上 from 必ず.幅の観測 where 種類='市を戦前へ' group by all) m
where o.種類='市を昔へ' and m.戦前の離れ=least(30,greatest(10,ceil(o.離れ/10.0)*10));
delete from 必ず.幅の観測 where 種類='市を戦前へ';
insert into 必ず.幅の観測 by name select '市を戦前へ' 種類,* from 戦前;
drop table 戦前;

-- 幅が信用できるかの確かめ。地域を 2 つに分け、片方だけで幅を作り、もう片方の本当の値が入る割合を数える。狙いは 90%。
create view 必ず.幅の確かめ as
with 級 as(select case when 種類='市を昔へ' and 基の年-離れ>1975 then null else 種類 end 種,問い,離れ,比,基の年+case when 種類 like '%先へ' then 離れ else -離れ end 当てた年,hash(地域コード)%2 半,case when 種類 like '市%' then case when 規模<10000 then 0 when 規模<100000 then 1 else 2 end when 種類 in('国を先へ','復元の違い','推計の違い','国を世界から昔へ') then 必ず.国の級(規模) else 0 end 級 from 必ず.試し),
片方 as(select 種,問い,級,離れ,半,quantile_cont(比,0.05) 下,quantile_cont(比,0.95) 上 from 級 group by all having count(*)>=20)
select t.種 種類,count(*) 試した数,round(100*avg((t.比 between q.下 and q.上)::integer),1) 入る割合,round(100*median(abs(t.比-1)),1) 外れの真ん中 from 級 t join 片方 q on q.種=t.種 and q.問い=t.問い and q.級=t.級 and q.離れ=t.離れ and q.半<>t.半 group by 1 order by 1;

create table 必ず.幅 as
with 組 as(select 種類,問い,規模の級,max(離れ) 最大 from 必ず.幅の観測 group by all),
引く as(select g.*,離.離れ,least(離.離れ,g.最大) 使う離れ,case when g.種類 like '%年齢%' then 1 else sqrt(離.離れ/least(離.離れ,g.最大)) end 広げる from 組 g,range(1,2100) 離(離れ))
select q.種類,q.問い,q.規模の級,q.離れ::integer 離れ,o.下*広げる 下,o.上*広げる 上
from 引く q asof join 必ず.幅の観測 o on o.種類=q.種類 and o.問い=q.問い and o.規模の級=q.規模の級 and o.離れ>=q.使う離れ;

create macro 必ず.規模の級(コード,人口) as case when コード like '%000' then 0 when 人口<10000 then 0 when 人口<100000 then 1 else 2 end;
create macro 必ず.年齢の名(区分) as case 区分 when 0 then '0～14歳' when 1 then '15～64歳' when 2 then '65歳以上' else '総数' end;
create macro 必ず.問い(性,年齢) as case when 性='総数' and 年齢='総数' then '総数' when 年齢='総数' then '性' when 性='総数' then '年齢' else '性と年齢' end;
-- 人の数の幅と、中身の幅は、二乗して足して平方根にする。
-- 5 年ごとの節の答え。1920 年から 2020 年までは国勢調査の年、その先は国連の見通しから。
create table 必ず.支点 as
with 値 as(select 地域コード,年,coalesce(性,'総数') 性,必ず.年齢の名(区分) 年齢,sum(値) 値 from 必ず.節の中身 group by 地域コード,年,grouping sets((性),(区分),(性,区分),())),
並び as(select v.地域コード,v.年,v.性,v.年齢,case when v.性='総数' and v.年齢='総数' then i.値 else v.値 end 値,i.値 人口,i.段,i.方法,i.離れ,i.当時の市,必ず.問い(v.性,v.年齢) 問い from 値 v join 必ず.節の印 i using(地域コード,年)),
使う as(
    select p.*,種類,問 from 並び p,(values('国を先へ'),('県を先へ'),('市を先へ'),('市を昔へ'),('市を戦前へ'),('国の年齢を先へ'),('県の年齢を先へ'),('市の年齢を先へ'),('県の年齢を昔へ'),('市の年齢を昔へ')) k(種類),lateral(select case when k.種類 like '%年齢%' then p.問い else '総数' end 問)
    where case k.種類
        when '国を先へ' then p.年>2020 when '県を先へ' then p.年>2020 and p.地域コード like '%000' and p.地域コード<>'00000' when '市を先へ' then p.年>2020 and p.地域コード not like '%000'
        when '市を昔へ' then p.年 between 1950 and 2020 and p.離れ>0 and p.地域コード not like '%000' when '市を戦前へ' then p.年<1950 and p.地域コード not like '%000'
        when '国の年齢を先へ' then p.年>2020 and p.問い<>'総数' when '県の年齢を先へ' then p.年>2020 and p.問い<>'総数' and p.地域コード like '%000' and p.地域コード<>'00000' when '市の年齢を先へ' then p.年>2020 and p.問い<>'総数' and p.地域コード not like '%000'
        when '県の年齢を昔へ' then p.年=1945 and p.問い<>'総数' and p.地域コード like '%000'
        when '市の年齢を昔へ' then p.年<1980 and p.問い<>'総数' and p.地域コード not like '%000' end),
足した as(
    select u.地域コード,u.年,u.性,u.年齢,sqrt(sum(w.下*w.下)) 下,sqrt(sum(w.上*w.上)) 上 from 使う u
        join 必ず.幅 w on w.種類=u.種類 and w.問い=u.問 and w.規模の級=case when u.種類 like '市%' then 必ず.規模の級(u.地域コード,u.人口) when u.種類='国を先へ' then 2 else 0 end
            and w.離れ=case when u.種類 like '%先へ' then u.年-2020 when u.種類='県の年齢を昔へ' then 5 when u.種類='市の年齢を昔へ' then 1980-u.年 else u.離れ end
    group by all),
数えた as(select 地域コード,年,coalesce(性,'総数') 性,必ず.年齢の名(区分) 年齢,sum(値) 生 from 必ず.中身の数えた値 where 区分 is not null group by 地域コード,年,grouping sets((区分),(性,区分))),
分からない as(select 地域コード,年,coalesce(性,'総数') 性,sum(人) 人 from 必ず.不詳 group by 地域コード,年,rollup(性)),
-- 全国の数えた値と不詳は、県の合計。
数えた全部 as(from 数えた union all select '00000',年,性,年齢,sum(生) from 数えた where 地域コード like '%000' group by all),
分からない全部 as(from 分からない union all select '00000',年,性,sum(人) from 分からない where 地域コード like '%000' group by all)
-- 今の市の範囲には、当時の市が入っている。当時の市の人口が分かる年は、それを下の端に使う。
select p.地域コード,p.年,p.性,p.年齢,p.値,
    case when s.生 is not null and p.離れ=0 then s.生 when p.値=0 then 0 when p.問い='総数' and p.離れ>0 then least(p.値,greatest(p.値*exp(-coalesce(a.下,0)),p.当時の市)) else p.値*exp(-coalesce(a.下,0)) end 下,
    case when s.生 is not null and p.離れ=0 then s.生+n.人 when p.値=0 and p.年>2020 then (select b.値 from 並び b where b.地域コード=p.地域コード and b.年=2010 and b.性=p.性 and b.年齢=p.年齢) else p.値*exp(coalesce(a.上,0)) end 上,
    case when p.年>2020 or p.段 not in('元の値','足し算') then p.段
        when p.年齢='総数' and (p.性='総数' or s2.ある) then p.段
        when s.生 is not null and n.人=0 then p.段
        else '近い材料' end 段,
    case when p.年>2020 then p.方法||case when p.値=0 then '。2020 年に人がいなかったので 0 のまま。上の端は 2010 年の人口' else '' end
        when p.問い='総数' then p.方法
        when p.年齢='総数' and s2.ある then p.方法
        when s.生 is not null and n.人=0 then p.方法
        when s.生 is not null then p.方法||'。年齢の分からない人を、分かっている人と同じ割合で分けた'
        when p.地域コード like '%000' then p.方法||'。中身は、1940 年と 1950 年の割合の間を取った'
        else p.方法||'。男女と年齢は、県の中身に、1980 年の県との違いを掛けた' end 方法
from 並び p left join 足した a using(地域コード,年,性,年齢) left join 数えた全部 s using(地域コード,年,性,年齢) left join 分からない全部 n on n.地域コード=p.地域コード and n.年=p.年 and n.性=p.性
    left join (select distinct 地域コード,年,true ある from 数えた全部) s2 on s2.地域コード=p.地域コード and s2.年=p.年;

create table 必ず.地域の名 as
select '00000' 地域コード,'日本' 地域名 union all select コード,名前 from 地域.市区町村 where 段='都道府県' union all select 地域コード,地域名 from 必ず.市の名簿;

-- 世界の国。1949 年までは復元、1950 年から 2023 年までは国連の推計、その先は国連の見通し。
create table 必ず.国の人口 as
with 昔 as(
    select o.国,o.年,o.値,least(o.下,o.値*exp(coalesce(w.下,0)))*exp(coalesce(h.下,0)) 下,greatest(o.上,o.値*exp(coalesce(w.上,0)))*exp(coalesce(h.上,0)) 上,o.段,o.方法
    from 必ず.国の昔 o join 必ず.国の復元 n on n.国=o.国 and n.資料='国連' and n.年=1950
        -- 明治と大正の日本は、戸籍を数えた国の推計なので、復元どうしの違いではなく、公表された推計どうしの違いを使う。
        left join 必ず.幅 w on w.種類=case when o.方法 like '統計年鑑%' then '推計の違い' else '復元の違い' end and w.離れ=case when o.方法 like '統計年鑑%' then 1 else 1950-o.年 end and w.規模の級=必ず.国の級(o.値)
        left join 必ず.幅 h on h.種類='国を世界から昔へ' and h.離れ=o.離れ and h.規模の級=必ず.国の級(n.値)),
今 as(
    select r.国,r.年,r.値,least(r.値*exp(e.下),coalesce(m.小,r.値))*exp(coalesce(f.下,0)) 下,greatest(r.値*exp(e.上),coalesce(m.大,r.値))*exp(coalesce(f.上,0)) 上,case when r.年<=2023 then '公表された推計' else '見通し' end 段,case when r.年<=2023 then '国連の推計' else '国連の中位の見通し' end 方法
    from 必ず.国の復元 r join 必ず.幅 e on e.種類='推計の違い' and e.離れ=1 and e.規模の級=必ず.国の級(r.値) left join (select 国,年,min(値) 小,max(値) 大 from 必ず.国の復元 where 資料<>'国連' group by all) m on m.国=r.国 and m.年=r.年 left join 必ず.幅 f on f.種類='国を先へ' and f.離れ=r.年-2023 and f.規模の級=必ず.国の級(r.値)
    where r.資料='国連')
from 昔 union all from 今 order by 国,年;

create table 必ず.国の割合 as
select 国,年,coalesce(性,'総数') 性,必ず.年齢の名(区分) 年齢,sum(値)/sum(sum(値)) filter(性 is null and 区分 is null) over(partition by 国,年) 割合 from 必ず.国の年齢 group by 国,年,grouping sets((性),(区分),(性,区分),());
