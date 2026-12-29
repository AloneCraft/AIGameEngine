-- 窓口。その年の、日本と、全部の県と、全部の市町村。隠した市は入っていない。
create macro 必ず.その年の日本(問う年) as table
with 端 as(select case when 問う年<1920 then 1920 else 問う年-問う年%5 end 前,case when 問う年<1920 then 1920 when 問う年%5=0 then 問う年 else 問う年-問う年%5+5 end 後,case when 問う年<1920 then 0 else (問う年%5)/5.0 end 進み),
二つ as(
    select a.地域コード,a.性,a.年齢,a.値+(b.値-a.値)*進み 値,a.下 甲の下,a.上 甲の上,greatest(a.上,b.上) 大きい上,a.段,a.方法,t.値 人口,
        greatest(coalesce(ln(nullif(a.値,0)/nullif(a.下,0)),0),coalesce(ln(nullif(b.値,0)/nullif(b.下,0)),0)) 下,greatest(coalesce(ln(nullif(a.上,0)/nullif(a.値,0)),0),coalesce(ln(nullif(b.上,0)/nullif(b.値,0)),0)) 上
    from 端 join 必ず.支点 a on a.年=端.前 join 必ず.支点 b on b.年=端.後 and b.地域コード=a.地域コード and b.性=a.性 and b.年齢=a.年齢 join 必ず.支点 t on t.年=a.年 and t.地域コード=a.地域コード and t.性='総数' and t.年齢='総数'),
-- 1920 年より前は、男女と年齢の形を、全国の形の動きに合わせて動かす。どの地域も、総数は変えない。
国の形 as(select * from 必ず.昔の形(問う年) where 国='JPN'),
動かした as(select v.地域コード,v.性,v.年齢,v.値*f.倍 値 from 二つ v join 国の形 f on f.性=v.性 and f.年齢=v.年齢 where 問う年<1920 and v.性<>'総数' and v.年齢<>'総数'),
昔の値 as(select 地域コード,coalesce(性,'総数') 性,coalesce(年齢,'総数') 年齢,sum(値) 値 from 動かした group by 地域コード,grouping sets((性,年齢),(性),(年齢),())),
昔の二つ as(select v.* replace(case when s.値>0 then h.値*v.人口/s.値 else v.値 end as 値) from 二つ v join 昔の値 h using(地域コード,性,年齢) join 昔の値 s on s.地域コード=v.地域コード and s.性='総数' and s.年齢='総数'),
昔の幅 as(
    select 種類,問い,規模の級,下,上 from 必ず.幅 where 種類='市を戦前へ' and 離れ=1950-問う年 or 種類='県の年齢を昔へ' and 離れ=1920-問う年 or 種類='市の年齢を昔へ' and 離れ=1980-問う年),
昔の足し as(
    select v.地域コード,v.性,v.年齢,coalesce(sqrt(sum(w.下*w.下)),0) 下,coalesce(sqrt(sum(w.上*w.上)),0) 上 from 二つ v left join 昔の幅 w
        on w.問い=case when w.種類 like '%年齢%' then 必ず.問い(v.性,v.年齢) else '総数' end
        and case when w.種類 like '市%' then v.地域コード not like '%000' and w.規模の級=必ず.規模の級(v.地域コード,v.人口) when w.種類='県の年齢を昔へ' then v.地域コード like '%000' and v.地域コード<>'00000' else true end
    where 問う年<1920 group by all),
答 as(
    select v.地域コード,v.性,v.年齢,v.値*動き*k.値/t.値 値,v.値*動き/t.値*k.値*exp(-sqrt(pow(ln(k.値/k.下),2)+f.下*f.下+pow((1-町の重み)*z.下,2)+pow(町の重み*b.下,2)+coalesce(h.下*h.下,0))) 下,v.値*動き/t.値*k.値*exp(sqrt(pow(ln(k.上/k.値),2)+f.上*f.上+pow((1-町の重み)*z.上,2)+pow(町の重み*b.上,2)+coalesce(h.上*h.上,0))) 上,case when 問う年>=1873 and v.地域コード like '%000' then '近い材料' else '遠い材料' end 段,case when v.地域コード='00000' then k.方法 else h.元||'から求めた県の割合を、その年の全国の人口に掛けた。'||case when v.地域コード like '%000' then '' when coalesce(c.町がある,false) then '県の中の割合は、明治の町の人口と、1920 年の残りの範囲から求めた。' else '県の中の割合は、1920 年の割合を、町でない人の増え方に合わせた。' end||'今の範囲に住んでいた人の数を表す。全国は、'||k.方法 end||case when v.年齢<>'総数' then '。年齢の形は、1920 年の形と、人口の増え方と平均寿命から組み立てた形を混ぜた' when v.性<>'総数' then '。男女の割合は、1920 年の割合から求めた' else '' end 方法
        from 昔の二つ v join 国の形 f on f.性=v.性 and f.年齢=v.年齢 join 必ず.国の人口 k on k.国='JPN' and k.年=問う年 join 必ず.支点 t on t.地域コード='00000' and t.年=1920 and t.性='総数' and t.年齢='総数' join 昔の足し z on z.地域コード=v.地域コード and z.性=v.性 and z.年齢=v.年齢
            left join 必ず.昔の割合(問う年) h on h.地域コード=substr(v.地域コード,1,2)||'000' and v.地域コード<>'00000' left join 必ず.昔の節 今 on 今.地域コード=h.地域コード and 今.年=1920 left join 必ず.昔の市の割合(問う年) c on c.地域コード=v.地域コード left join 必ず.町の幅 b on true,lateral(select coalesce(h.割合/今.割合,1)*coalesce(c.倍,1) 動き,case when 問う年>=1873 then coalesce(c.町の分,0) else 0 end 町の重み) where 問う年<1920
    union all
    select 地域コード,性,年齢,値,甲の下,甲の上,段,方法 from 二つ where 問う年>=1920 and 問う年%5=0
    union all
    select v.地域コード,v.性,v.年齢,v.値,v.値*exp(-greatest(v.下,-i.下)),case when v.値=0 then v.大きい上 else v.値*exp(greatest(v.上,i.上)) end,case when 問う年<2020 then '近い材料' else '見通し' end,
        case when 問う年 between 1941 and 1949 then '前後の人口調査の間を直線でつないだ。戦争中の急な動きは入っていない' when 問う年<2020 then '前後の国勢調査の間を直線でつないだ' else '前後の 5 年ごとの見通しの間を直線でつないだ' end
        from 二つ v join 必ず.幅 i on i.離れ=5 and i.種類=case when v.地域コード like '%000' then '県の間の年' when 問う年<1980 then '市の間の年（1980年より前）' else '市の間の年' end and i.規模の級=必ず.規模の級(v.地域コード,v.人口) where 問う年>=1920 and 問う年%5<>0)
select 地域コード,地域名,問う年::integer 年,性,年齢,round(値)::bigint 値,round(下)::bigint 下,round(上)::bigint 上,段,方法 from 答 join 必ず.地域の名 using(地域コード);

-- その年の、世界全体と、日本のほかの全部の国。1950 年より前の年齢の形は、1950 年の形と、模型の形を混ぜる。
create macro 必ず.その年の世界(問う年) as table
select k.国 地域コード,n.国名 地域名,問う年::integer 年,r.性,r.年齢,round(k.値*r.割合)::bigint 値,round(k.下*r.割合*exp(coalesce(w.下,r.下,0)))::bigint 下,round(k.上*r.割合*exp(coalesce(w.上,r.上,0)))::bigint 上,k.段,
    k.方法||case when 問う年<1950 and 必ず.問い(r.性,r.年齢)<>'総数' then case when r.年齢='総数' then '。男女の割合は、1950 年の割合から求めた' else '。年齢の形は、1950 年の形と、人口の増え方と平均寿命から組み立てた形を混ぜた' end else '' end 方法
from 必ず.国の人口 k join (select 国,性,年齢,割合,null 下,null 上 from 必ず.国の割合 where 年=問う年 and 問う年>=1950 union all select 国,性,年齢,割合,下,上 from 必ず.昔の形(問う年) where 問う年<1950) r on r.国=k.国 join (select 国,国名 from 国の番号 union all select 'WLD','世界全体') n on n.国=k.国
    left join 必ず.幅 w on w.問い=必ず.問い(r.性,r.年齢) and w.種類='国の年齢を先へ' and w.離れ=問う年-2023
where k.年=問う年 and k.国<>'JPN';

-- 番号か名前から、地域の番号を探す。
create macro 必ず.合う地域(問う地域) as table
select 地域コード from 必ず.地域の名 where 地域コード=問う地域 or 地域名=問う地域 or 地域コード='00000' and 問う地域 in('JPN','Japan','全国') union select 国 from 国の番号 where 国<>'JPN' and (国=問う地域 or 国名=問う地域) union select 記号 from 必ず.州 where 記号=問う地域 or 名=問う地域 or 英語名=問う地域 or 規格の記号=問う地域 union select distinct '旧国-'||旧国 from 必ず.県と旧国 where 問う地域 in(旧国,旧国||'国','旧国-'||旧国) and 旧国<>'琉球' union select '47000' where 問う地域 in('琉球','琉球国') union select 'WLD' where 問う地域 in('WLD','World','世界','世界全体');

-- 1 つの地域の答え。番号でも名前でも聞ける。必ず 1 行以上を返し、答えられない時は、そのわけを段と方法に書く。
create macro 必ず.印の前の答え(問う地域,問う年) as table
with 全部 as(from 必ず.その年の日本(問う年) union all from 必ず.その年の世界(問う年) union all from 必ず.その年の州(問う年) union all from 必ず.その年の旧国(問う年)),
合う as(from 必ず.合う地域(問う地域)),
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

-- 窓口の検算。中身の間違いは、問い合わせるまで見つからないので、時代ごとに 1 年ずつ、実際に答えを出して調べる。
create view 必ず.窓口の止まる理由 as
with 答え as(from 必ず.その年の日本(1) union all from 必ず.その年の日本(1700) union all from 必ず.その年の日本(1860) union all from 必ず.その年の日本(1890) union all from 必ず.その年の日本(1919) union all from 必ず.その年の日本(1933) union all from 必ず.その年の日本(2033)),
世界の答え as(from 必ず.その年の世界(1) union all from 必ず.その年の世界(1700) union all from 必ず.その年の世界(1949) union all from 必ず.その年の世界(2000) union all from 必ず.その年の世界(2050))
select '窓口: '||年||' 年に、値が空か、幅の外にある所が '||count(*)||' ある' 内容 from (from 答え union all from 世界の答え) where 値 is null or 下 is null or 上 is null or 値<下-1 or 値>上+1 group by 年
union all select '窓口: '||年||' 年の日本の答えの数が違う' from 答え group by 年 having count(*)<>12*(select count(*) from 必ず.地域の名)
union all select '窓口: '||年||' 年に、県の和が全国と違う' from 答え where 性='総数' and 年齢='総数' and 地域コード like '%000' group by 年 having abs(sum(値) filter(地域コード<>'00000')-any_value(値) filter(地域コード='00000'))>50
-- 県の境をまたいで移った村があるので、0.6% までは許す。隠した市のある県は、和が県より小さいので調べない。
union all select '窓口: '||年||' 年に、市の和が県と違う県が '||count(*)||' ある' from (select a.年,n.県,sum(a.値) 和,any_value(k.値) 県の値 from 答え a join 必ず.市の名簿 n using(地域コード) join 答え k on k.地域コード=n.県 and k.年=a.年 and k.性='総数' and k.年齢='総数' where a.性='総数' and a.年齢='総数' and a.年<1920 and 県 not in(select 県 from 必ず.市の1920年 c join 必ず.支点 p on p.地域コード=c.県 and p.年=1920 and p.性='総数' and p.年齢='総数' group by 県 having abs(sum(c.値)/any_value(p.値)-1)>0.006) group by all) where abs(和/県の値-1)>0.007 and abs(和-県の値)>50 group by 年
union all select '窓口: 1 つの地域の答えが 12 行でない' where (select count(*) from 必ず.印の前の答え('全国',1700))<>12;
