-- 世帯の数と、所得の高さ。数えた年は公式の数。ほかの年は、日本全体の動きに、県の違いと市町村の違いを足す。

-- 昔の市町村を、2020 年 10 月 1 日の市町村に足し合わせる。
create table 出来事.家の数 as
select e.何,e.年,m.市のコード 地域コード,sum(e.値) 値
from 出来事.元 e join 出来事.今へ k on k.資料=e.資料 and k.コード=e.地域コード join 地域.市にまとめる m on m.コード=k.今のコード
where (e.何 like '世帯%' or e.何 like '所得%') and e.地域コード not like '%000' and m.市のコード in(select 地域コード from 必ず.市の名簿)
group by all having not bool_or(k.分かれた or e.値 is null)
union all select 何,年,地域コード,値 from 出来事.元 where (何 in('世帯_1人','世帯_核家族','世帯_一般') or 何 like '所得%') and 地域コード like '%000' and 値 is not null
union all select 何,年,'00000',sum(値) from 出来事.元 where (何 in('世帯_1人','世帯_核家族') or 何 like '所得%') and 地域コード like '%000' group by all;

create macro 出来事.伸ばす(割合) as ln(割合/(1-割合));
create macro 出来事.縮める(値) as 1/(1+exp(-値));

-- 比べる数。世帯の総数は、1 世帯あたりの人数の対数。1 人の世帯と核家族の世帯は、世帯の中の割合。
create table 出来事.家の節 as
with 人 as(select 年,地域コード,若い+働く+年寄り 人数 from 出来事.人),
-- 1955 年までは、下宿の 1 人を世帯に数えない「普通世帯」だけがある。両方ある 1960 年の比で、今の数え方にそろえる［仮定］。
普通 as(select a.年,a.地域コード,a.値*c.値/b.値 値 from 出来事.元 a join 出来事.元 b on b.何=a.何 and b.地域コード=a.地域コード and b.年=1960 join 出来事.元 c on c.何='世帯_一般' and c.地域コード=a.地域コード and c.年=1960 where a.何='世帯_普通' and a.年<1960 and a.値>0),
総 as(select 年,地域コード,値,true 数えたか from 出来事.家の数 where 何='世帯_一般' union all select *,false from 普通 union all select 年,地域コード,値,true from 出来事.家の数 where 何='世帯_総数'),
一人 as(select substr(a.何,7) 種類,a.年,出来事.伸ばす(a.値/b.値) 比 from 出来事.元 a join 出来事.元 b on a.何='人数_1人_'||substr(b.何,7) and b.年=a.年 where b.何 like '人数_総数_%'),
一人の線 as(select 年,比 from 一人 where 種類='一般' union all select 年,比+(select 比 from 一人 where 種類='一般' and 年=1960)-(select 比 from 一人 where 種類='普通' and 年=1960) from 一人 where 種類='普通' and 年<1960)
select '世帯' 何,地域コード,年,ln(人数/値) 比,値,数えたか from 総 join 人 using(年,地域コード) where 人数>0 and 値>0
union all select '1人の世帯','00000',年,比,null,false from 一人の線 where 年<2005
union all select case a.何 when '世帯_1人' then '1人の世帯' else '核家族の世帯' end,a.地域コード,a.年,出来事.伸ばす(greatest(a.値,0.5)/b.値),a.値,true from 出来事.家の数 a join 総 b using(年,地域コード) where a.何 in('世帯_1人','世帯_核家族') and b.数えたか and a.値<b.値
union all select '所得',a.地域コード,a.年,ln(a.値/b.値)-ln(c.値/d.値),a.値/b.値*100,true from 出来事.家の数 a join 出来事.家の数 b using(年,地域コード) join 出来事.家の数 c on c.何=a.何 and c.年=a.年 and c.地域コード='00000' join 出来事.家の数 d on d.何=b.何 and d.年=b.年 and d.地域コード='00000' where a.何='所得_総額' and b.何='所得_納税者' and b.値>0;

-- 上の地域との違い。市町村は県と、県は日本全体と比べる。所得は、どちらも日本全体と比べた数のまま持つ。
create table 出来事.家の差 as
select a.何,a.地域コード,case when a.地域コード='00000' then '国' when a.地域コード like '%000' then '県' else '市' end 種類,a.年,a.比-case when a.地域コード='00000' or a.何='所得' then 0 else b.比 end 差,a.値,a.数えたか
from 出来事.家の節 a left join 出来事.家の節 b on b.何=a.何 and b.年=a.年 and b.地域コード=case when a.地域コード like '%000' then '00000' else left(a.地域コード,2)||'000' end
where a.地域コード='00000' or a.何='所得' or b.比 is not null;
create macro 出来事.家の級(人数) as case when 人数<3000 then 0 when 人数<30000 then 1 else 2 end;

-- 隠して当てる試し。「内」は、前後の数えた年から真ん中の年を当てる。「外」は、ある年までの値だけから、離れた年を当てる。
-- 日本全体の先の年は、近い 10 年の動きを弱めながら延ばす。動きは 20 年で約 3 分の 1 になる［仮定］。県と市町村は、違いを弱めながら延ばす。
create macro 出来事.延びる年数(離れ) as 20*(1-exp(-離れ/20.0));
create table 出来事.家の試し as
with 点 as(select d.*,case when 種類='市' then 出来事.家の級(p.若い+p.働く+p.年寄り) else 2 end 級 from 出来事.家の差 d join 出来事.人 p on p.年=2020 and p.地域コード=d.地域コード)
select '内' 所,m.何,m.種類,m.級,b.年-m.年 離れ,abs(m.差-(a.差+b.差)/2) 外れ from 点 m join 点 a using(何,地域コード) join 点 b using(何,地域コード) where m.年-a.年 in(2,3,5) and b.年-m.年=m.年-a.年
union all select '外',b.何,b.種類,b.級,abs(b.年-a.年),abs(b.差-a.差*出来事.弱める(abs(b.年-a.年))) from 点 a join 点 b using(何,地域コード) where a.種類<>'国' and a.年<>b.年
union all select '外',b.何,b.種類,b.級,b.年-a.年,abs(b.差-a.差-(a.差-c.差)/10*出来事.延びる年数(b.年-a.年)) from 点 a join 点 c on c.何=a.何 and c.地域コード=a.地域コード and c.年=a.年-10 join 点 b on b.何=a.何 and b.地域コード=a.地域コード and b.年>a.年 where a.種類='国' and a.年>=1970;
-- 外れは、離れた年数の平方根で広がると見る。日本全体の核家族は、4 回しか数えていないので、1 人の世帯の幅を使う。
create table 出来事.家の幅 as
with 生 as(select 所,何,種類,級,離れ,quantile_cont(外れ,0.9) 外れ,count(*) 個 from 出来事.家の試し where 離れ<=40 group by all),
幅 as(select 所,何,種類,級,max(外れ/sqrt(離れ)) 幅,sum(個) 個 from 生 group by all)
from 幅 where not(種類='国' and 何='核家族の世帯') union all select * replace('核家族の世帯' as 何) from 幅 where 種類='国' and 何='1人の世帯';

-- 所得の額のある、最後の年。
create table 出来事.所得の最後 as select max(年)::integer 年 from 出来事.元 where 何='所得_総額';
create macro 出来事.所得の最後の年() as (select 年 from 出来事.所得の最後);

create macro 出来事.その年の家(問う年) as table
with 節 as(select 何,地域コード,種類,max(年) filter(年<=問う年) 前,min(年) filter(年>=問う年) 後,arg_max(差,年) filter(年<=問う年) 前の差,arg_min(差,年) filter(年>=問う年) 後の差,(arg_max(差,年)-arg_max(差,年) filter(年<=2010))/10 傾き,any_value(値) filter(年=問う年 and 数えたか) 公式 from 出来事.家の差 group by all),
違い as(select *,case when 前 is null then 後-問う年 when 後 is null then 問う年-前 else least(問う年-前,後-問う年) end 離れ,前 is null or 後 is null 外か,
    case when 前=後 then 前の差 when 前 is null then 後の差*case when 種類='国' then 1 else 出来事.弱める(後-問う年) end when 後 is null and 種類='国' then 前の差+傾き*出来事.延びる年数(問う年-前) when 後 is null then 前の差*出来事.弱める(問う年-前) else 前の差+(後の差-前の差)*(問う年-前)/(後-前) end 差 from 節),
人 as(select 地域コード,sum(値) 人数,sum(下) 下,sum(上) 上 from 必ず.その年の日本(問う年) where 性='総数' and 年齢<>'総数' group by 地域コード),
級 as(select 地域コード,出来事.家の級(若い+働く+年寄り) 級 from 出来事.人 where 年=2020),
-- 1955 年までは、数え方をそろえた分の幅も足す［仮定］。
幅つき as(select d.*,sqrt(pow(coalesce(w.幅,0),2)*離れ+case when d.種類='国' and 問う年<1960 then case d.何 when '世帯' then 0.0025 else 0.25 end else 0 end) 幅 from 違い d join 級 g using(地域コード) left join 出来事.家の幅 w on w.所=case when 外か then '外' else '内' end and w.何=d.何 and w.種類=d.種類 and w.級=case when d.種類='市' then g.級 else 2 end),
足した as(
    select a.何,a.地域コード,a.差+coalesce(k.差,0)+coalesce(n.差,0) 比,sqrt(pow(a.幅,2)+pow(coalesce(k.幅,0),2)+pow(coalesce(n.幅,0),2)) 幅,a.公式,greatest(a.離れ,coalesce(n.離れ,0),coalesce(k.離れ,0)) 離れ,a.外か
    from 幅つき a left join 幅つき k on a.何<>'所得' and a.種類='市' and k.何=a.何 and k.地域コード=left(a.地域コード,2)||'000' left join 幅つき n on a.何<>'所得' and a.種類<>'国' and n.何=a.何 and n.地域コード='00000'),
総 as(select 地域コード,coalesce(公式,人数*exp(-比)) 値,case when 公式 is null then 人数*exp(-比)*exp(-sqrt(pow(幅,2)+pow(ln(人数/greatest(下,1)),2))) else 公式 end 下,case when 公式 is null then 人数*exp(-比)*exp(sqrt(pow(幅,2)+pow(ln(greatest(上,1)/人数),2))) else 公式 end 上 from 足した join 人 using(地域コード) where 何='世帯' and 人数>0),
答 as(
    select '世帯' 何,1 順,t.地域コード,round(t.値) 値,round(t.下) 下,round(least(t.上,p.上)) 上,f.公式 is not null 元か,f.離れ from 足した f join 総 t using(地域コード) join 人 p using(地域コード) where f.何='世帯'
    union all select f.何,case f.何 when '1人の世帯' then 2 else 3 end,地域コード,coalesce(f.公式,round(t.値*出来事.縮める(f.比))),case when f.公式 is null then round(t.下*出来事.縮める(f.比-f.幅)) else f.公式 end,case when f.公式 is null then least(round(t.上),round(t.上*出来事.縮める(f.比+f.幅))) else f.公式 end,f.公式 is not null,f.離れ from 足した f join 総 t using(地域コード) where f.何='1人の世帯' or f.何='核家族の世帯' and 問う年>=2005
    union all select '課税対象の所得（納税者 1 人、万円）',4,地域コード,round(公式,1),round(公式,1),round(公式,1),true,0 from 足した where 何='所得' and 公式 is not null
    union all select '所得の高さ（全国を 100）',5,地域コード,round(100*exp(比),1),round(100*exp(比-幅),1),round(100*exp(比+幅),1),公式 is not null,離れ from 足した where 何='所得' and 問う年 between 1975 and 2050)
select a.地域コード,g.地域名,問う年::integer 年,a.何,a.順,a.値,a.下,a.上,
    case when 元か and a.順<4 then '元の値' when 元か then '計算した値' when 問う年>2020 and a.順<4 or 問う年>出来事.所得の最後の年() then '見通し' when a.離れ<=20 then '近い材料' else '遠い材料' end 段,
    case when 元か and a.順<4 then '国勢調査の数' when 元か then '所得の合計を、所得割を納める人の数で割った' when 問う年>2020 then '近い 10 年の動きと、地域の違いを、弱めながら延ばした' when a.順=5 then '2005 年の全国との違いを、弱めながら昔へ延ばした' when 問う年<1960 then '日本全体と県の昔の世帯の大きさから求めた。世帯の数え方の違いは、1960 年の比で直した' else '前後の国勢調査の間をつなぎ、人口に掛けた' end 方法
from 答 a join 必ず.地域の名 g using(地域コード);

create macro 必ず.印の前の世帯(問う地域,問う年) as table
with 合う as(select 地域コード from 必ず.地域の名 where 地域コード=問う地域 or 地域名=問う地域 or 地域コード='00000' and 問う地域 in('JPN','Japan','全国')),
出た as(from 出来事.その年の家(問う年) where 地域コード in(select 地域コード from 合う) and 問う年 between 1872 and 2100)
select * exclude(順) from (from 出た union all
select 問う地域,問う地域,問う年::integer,q.何,q.順,null,null,null,case when exists(from 封印した名 where 名=問う地域) then '封印している' else '材料がない' end,
    case when exists(from 封印した名 where 名=問う地域) then '最後の採点まで中を見ない市なので、値を返さない' when not exists(from 合う) then '答えられるのは、日本の全国、県、市町村だけ' when q.順=3 and 問う年<2005 then '核家族の数を読んだのは 2005 年から' when q.順=4 then '所得の額を読んだのは、2005 年から '||出来事.所得の最後の年()||' 年まで' else '答えられる年の外か、その年に人がいない' end
from (values('世帯',1),('1人の世帯',2),('核家族の世帯',3),('課税対象の所得（納税者 1 人、万円）',4),('所得の高さ（全国を 100）',5)) q(何,順) where not exists(from 出た o where o.順=q.順)) order by 地域コード,順;

-- 検算。
create view 出来事.家の止まる理由 as
select '世帯: '||何||' '||年||' 年に、市の和が県と違う県が '||count(*)||' ある' 内容 from (
    select c.何,c.年,left(c.地域コード,2) 県,sum(c.値) 和,any_value(k.値) 県の値 from 出来事.家の数 c join 出来事.家の数 k on k.何=case when c.何='世帯_総数' then '世帯_一般' else c.何 end and k.年=c.年 and k.地域コード=left(c.地域コード,2)||'000' where c.地域コード not like '%000' and left(c.地域コード,2)<>'23' group by all) where abs(和-県の値)>case when 県='19' then 県の値*0.005 when 何='所得_総額' then 100 else 1 end group by 何,年
union all select '世帯: '||何||' '||年||' 年に、県の和が全国と違う' from (select 何,年,sum(値) filter(地域コード<>'00000') 和,max(値) filter(地域コード='00000') 国 from 出来事.家の数 where 地域コード like '%000' group by all) where abs(和/国-1)>0.0001
union all select '世帯: 2020 年の値のない市町村が '||count(*)||' ある' from (select 地域コード from 必ず.市の名簿 except select 地域コード from 出来事.家の数 where 何='世帯_総数' and 年=2020) having count(*)>5;
