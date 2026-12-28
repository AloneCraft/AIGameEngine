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

-- 窓口。その年の、日本と、全部の県と、全部の市町村。隠した市は入っていない。
create macro 必ず.その年の日本(問う年) as table
with 端 as(select case when 問う年<1920 then 1920 else 問う年-問う年%5 end 前,case when 問う年<1920 then 1920 when 問う年%5=0 then 問う年 else 問う年-問う年%5+5 end 後,case when 問う年<1920 then 0 else (問う年%5)/5.0 end 進み),
二つ as(
    select a.地域コード,a.性,a.年齢,a.値+(b.値-a.値)*進み 値,a.下 甲の下,a.上 甲の上,greatest(a.上,b.上) 大きい上,a.段,a.方法,t.値 人口,
        greatest(coalesce(ln(nullif(a.値,0)/nullif(a.下,0)),0),coalesce(ln(nullif(b.値,0)/nullif(b.下,0)),0)) 下,greatest(coalesce(ln(nullif(a.上,0)/nullif(a.値,0)),0),coalesce(ln(nullif(b.上,0)/nullif(b.値,0)),0)) 上
    from 端 join 必ず.支点 a on a.年=端.前 join 必ず.支点 b on b.年=端.後 and b.地域コード=a.地域コード and b.性=a.性 and b.年齢=a.年齢 join 必ず.支点 t on t.年=a.年 and t.地域コード=a.地域コード and t.性='総数' and t.年齢='総数'),
昔の幅 as(
    select 種類,問い,規模の級,下,上 from 必ず.幅 where 種類='市を戦前へ' and 離れ=1950-問う年 or 種類 in('県の年齢を昔へ','国の年齢を昔へ') and 離れ=1920-問う年 or 種類='市の年齢を昔へ' and 離れ=1980-問う年),
昔の足し as(
    select v.地域コード,v.性,v.年齢,coalesce(sqrt(sum(w.下*w.下)),0) 下,coalesce(sqrt(sum(w.上*w.上)),0) 上 from 二つ v left join 昔の幅 w
        on w.問い=case when w.種類 like '%年齢%' then 必ず.問い(v.性,v.年齢) else '総数' end
        and case when w.種類 like '市%' then v.地域コード not like '%000' and w.規模の級=必ず.規模の級(v.地域コード,v.人口) when w.種類='県の年齢を昔へ' then v.地域コード like '%000' and v.地域コード<>'00000' else true end
    where 問う年<1920 group by all),
答 as(
    select v.地域コード,v.性,v.年齢,v.値*動き*k.値/t.値 値,v.値*動き/t.値*k.値*exp(-sqrt(pow(ln(k.値/k.下),2)+z.下*z.下+coalesce(h.下*h.下,0))) 下,v.値*動き/t.値*k.値*exp(sqrt(pow(ln(k.上/k.値),2)+z.上*z.上+coalesce(h.上*h.上,0))) 上,case when 問う年>=1873 and v.地域コード like '%000' then '近い材料' else '遠い材料' end 段,case when v.地域コード='00000' then k.方法||case when 必ず.問い(v.性,v.年齢)<>'総数' then '。男女と年齢は、1920 年の形のまま' else '' end else h.元||'から求めた県の割合を、その年の全国の人口に掛けた。'||case when v.地域コード like '%000' then '' else '県の中の割合は 1920 年のまま。' end||'今の範囲に住んでいた人の数を表す。全国は、'||k.方法 end 方法
        from 二つ v join 必ず.国の人口 k on k.国='JPN' and k.年=問う年 join 必ず.支点 t on t.地域コード='00000' and t.年=1920 and t.性='総数' and t.年齢='総数' join 昔の足し z on z.地域コード=v.地域コード and z.性=v.性 and z.年齢=v.年齢
            left join 必ず.昔の割合(問う年) h on h.地域コード=substr(v.地域コード,1,2)||'000' and v.地域コード<>'00000' left join 必ず.昔の節 今 on 今.地域コード=h.地域コード and 今.年=1920,lateral(select coalesce(h.割合/今.割合,1) 動き) where 問う年<1920
    union all
    select 地域コード,性,年齢,値,甲の下,甲の上,段,方法 from 二つ where 問う年>=1920 and 問う年%5=0
    union all
    select v.地域コード,v.性,v.年齢,v.値,v.値*exp(-greatest(v.下,-i.下)),case when v.値=0 then v.大きい上 else v.値*exp(greatest(v.上,i.上)) end,case when 問う年<2020 then '近い材料' else '見通し' end,
        case when 問う年 between 1941 and 1949 then '前後の人口調査の間を直線でつないだ。戦争中の急な動きは入っていない' when 問う年<2020 then '前後の国勢調査の間を直線でつないだ' else '前後の 5 年ごとの見通しの間を直線でつないだ' end
        from 二つ v join 必ず.幅 i on i.離れ=5 and i.種類=case when v.地域コード like '%000' then '県の間の年' when 問う年<1980 then '市の間の年（1980年より前）' else '市の間の年' end and i.規模の級=必ず.規模の級(v.地域コード,v.人口) where 問う年>=1920 and 問う年%5<>0)
select 地域コード,地域名,問う年::integer 年,性,年齢,round(値)::bigint 値,round(下)::bigint 下,round(上)::bigint 上,段,方法 from 答 join 必ず.地域の名 using(地域コード);

-- その年の、世界全体と、日本のほかの全部の国。年齢の形は、1950 年より前は 1950 年の形を使う。
create macro 必ず.その年の世界(問う年) as table
select k.国 地域コード,n.国名 地域名,問う年::integer 年,r.性,r.年齢,round(k.値*r.割合)::bigint 値,round(k.下*r.割合*exp(-sqrt(coalesce(w.下*w.下,0))))::bigint 下,round(k.上*r.割合*exp(coalesce(w.上,0)))::bigint 上,k.段,
    k.方法||case when 問う年<1950 and 必ず.問い(r.性,r.年齢)<>'総数' then '。男女と年齢は、1950 年の形のまま' else '' end 方法
from 必ず.国の人口 k join 必ず.国の割合 r on r.国=k.国 and r.年=greatest(問う年,1950) join (select 国,国名 from 国の番号 union all select 'WLD','世界全体') n on n.国=k.国
    left join 必ず.幅 w on w.問い=必ず.問い(r.性,r.年齢) and w.種類=case when 問う年<1950 then '国の年齢を昔へ' when 問う年>2023 then '国の年齢を先へ' end and w.離れ=case when 問う年<1950 then 1950-問う年 else 問う年-2023 end
where k.年=問う年 and k.国<>'JPN';

-- 1 つの地域の答え。番号でも名前でも聞ける。必ず 1 行以上を返し、答えられない時は、そのわけを段と方法に書く。
create macro 必ず.答える(問う地域,問う年) as table
with 全部 as(from 必ず.その年の日本(問う年) union all from 必ず.その年の世界(問う年) union all from 必ず.その年の州(問う年) union all from 必ず.その年の旧国(問う年)),
合う as(select 地域コード from 必ず.地域の名 where 地域コード=問う地域 or 地域名=問う地域 or 地域コード='00000' and 問う地域 in('JPN','Japan','全国') union select 国 from 国の番号 where 国<>'JPN' and (国=問う地域 or 国名=問う地域) union select 記号 from 必ず.州 where 記号=問う地域 or 名=問う地域 or 英語名=問う地域 or 規格の記号=問う地域 union select distinct '旧国-'||旧国 from 必ず.県と旧国 where 問う地域 in(旧国,旧国||'国','旧国-'||旧国) and 旧国<>'琉球' union select '47000' where 問う地域 in('琉球','琉球国') union select 'WLD' where 問う地域 in('WLD','World','世界','世界全体')),
出た as(select a.* from 全部 a join 合う using(地域コード))
from 出た union all
select 問う地域,問う地域,問う年::integer,'総数','総数',null,null,null,
    case when exists(from 封印した名 where 名=問う地域) then '封印している' when not exists(from 合う) then '地域が見つからない' else '材料がない' end,
    case when exists(from 封印した名 where 名=問う地域) then '最後の採点まで中を見ない市なので、値を返さない' when not exists(from 合う) then '2020 年 10 月の市町村の番号か名前、県の名前、国の 3 文字の記号、世界の州の名前か番号で聞く' when 問う年 between 1920 and 2100 then '旧国の人口は 1919 年まで答える。その後は、今の県か市町村の名前で聞く' else '答えられるのは、西暦 1 年から 2100 年まで' end
where not exists(from 出た);

-- 検算。元の値と推定が混ざっていないこと、どの市もどの節にも値があること、足し算が合うこと。
create view 必ず.止まる理由 as
select '必ず答える: 値のない所が '||count(*)||' ある' 内容 from 必ず.支点 where 値 is null or isnan(値) or 下 is null or 上 is null or isnan(下) or isnan(上) having count(*)>0
union all select '必ず答える: '||年||' 年の地域の数が '||count(distinct 地域コード)||' で、名簿と違う' from 必ず.支点 group by 年 having count(*)<>12*(select count(*) from 必ず.地域の名)
union all select '必ず答える: 値が幅の外にある所が '||count(*)||' ある' from 必ず.支点 where 値<下-0.5 or 値>上+0.5 having count(*)>0
union all select '必ず答える: 元の値か足し算と書いてあるのに、元の表と違う所が '||count(*)||' ある' from 必ず.支点 p left join (
        select 地域コード,年,性,'総数' 年齢,値 from 長い年.今の市町村 where 値の扱い='数えた値' and 年齢の下限 is null
        union all select 地域コード,年,性,必ず.年齢の名(case 年齢の下限 when 0 then 0 when 15 then 1 else 2 end),値 from 長い年.今の市町村 where 値の扱い='数えた値' and 年齢の下限 is not null
        union all select 地域コード,年,'総数','総数',値 from 長い年.紙の今の市町村 where not 欠けがある and not 推定を含む and 年<1980
        union all select 地域コード,年,性,'総数',値 from 長い年.値 where 資料='国勢調査1920から2020_年齢5歳_県' and 段='都道府県' and 値の扱い='数えた値' and 年齢の下限 is null and 配偶関係 is null
        union all select 地域コード,年,性,必ず.年齢の名(case 年齢の下限 when 0 then 0 when 15 then 1 else 2 end),値 from 長い年.値 where 資料='国勢調査1920から2020_年齢5歳_県' and 段='都道府県' and 値の扱い='数えた値' and 再掲 and 年<>1945 and 配偶関係 is null) m using(地域コード,年,性,年齢)
    where p.段 in('元の値','足し算') and p.地域コード<>'00000' and (m.値 is null or abs(m.値-p.値)>0.5) having count(*)>0
union all select '必ず答える: 元の値か足し算なのに、幅がある所が '||count(*)||' ある' from 必ず.支点 where 段 in('元の値','足し算') and (abs(上-値)>0.5 or abs(下-値)>0.5) having count(*)>0
union all select '必ず答える: 県の合計が全国と違う年が '||count(*)||' ある' from (select 年,性,年齢,sum(値) filter(地域コード<>'00000') 和,sum(値) filter(地域コード='00000') 国 from 必ず.支点 where 地域コード like '%000' group by all) where abs(和/国-1)>0.0005 having count(*)>0
-- 県の境をまたいで移った村があるので、0.3% までは許す。紙の表を読んだ年は、読めない町があるので 0.6% までとする。1950 年の鹿児島県は、奄美群島の分だけ違う。
union all select '必ず答える: 市の合計が県と違う所が '||count(*)||' ある' from (select p.年,n.県,sum(p.値) 和,any_value(k.値) 県の値 from 必ず.支点 p join 必ず.市の名簿 n using(地域コード) join 必ず.支点 k on k.地域コード=n.県 and k.年=p.年 and k.性='総数' and k.年齢='総数' where p.性='総数' and p.年齢='総数' and n.県 not in(select 地域コード from 長い年.使う where 隠した市がある) group by all) where abs(和/県の値-1)>case when 年 in(1955,1960) then 0.006 else 0.003 end and not(県='46000' and 年=1950) having count(*)>0
union all select '必ず答える: 国の値がない所がある' where (select count(*) from 必ず.国の人口 where 国<>'JPN')<>(select count(*)*2100 from (select distinct 国 from 必ず.国の人口 where 国<>'JPN'))
union all select '必ず答える: 復元が、幅の外にある所が '||count(*)||' ある' from 必ず.国の人口 k join 必ず.国の復元 r using(国,年) where (k.国<>'JPN' or k.年<1920) and (r.値<k.下*0.999999 or r.値>k.上*1.000001) having count(*)>0
union all select '必ず答える: 国連の日本の値と国勢調査の違いが、1980 年までは 3%、その後は 0.3% を超える年が '||count(*)||' ある' from 必ず.支点 p join 必ず.国の復元 r on r.国='JPN' and r.資料='国連' and r.年=p.年 where p.地域コード='00000' and p.性='総数' and p.年齢='総数' and p.年<=2020 and abs(r.値/p.値-1)>case when p.年<=1980 then 0.03 else 0.003 end having count(*)>0;
