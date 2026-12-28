-- 15 歳以上の人の分かれ方。3 つの問い（産業、配偶関係、学歴）のどれも、区分の割合の和が 1 になる。
-- 産業は「働いていない」も 1 つの区分にする。学歴は、卒業した一番上の学校の段で分け、短大、高専、大学、大学院を「高等」にまとめる。
create table 内訳.区分(問い varchar,順 integer,区分 varchar,説明 varchar);
insert into 内訳.区分 values('産業',1,'第1次産業','農業、林業、漁業'),('産業',2,'第2次産業','鉱業、建設業、製造業'),('産業',3,'第3次産業','そのほかの産業'),('産業',4,'働いていない','仕事を探している人、家事、通学、高齢など'),
    ('配偶関係',1,'未婚','未婚'),('配偶関係',2,'有配偶','有配偶'),('配偶関係',3,'死別','死別'),('配偶関係',4,'離別','離別'),
    ('学歴',1,'初等','小学校、中学校、昔の高等小学校を卒業'),('学歴',2,'中等','高校、昔の中学校を卒業'),('学歴',3,'高等','短大、高専、大学、大学院を卒業'),('学歴',4,'在学','在学中'),('学歴',5,'未就学','学校に入ったことがない');

-- 数えた人。昔の市町村は、2020 年 10 月 1 日の市町村に足し合わせる。2 つ以上に分かれた町村が入る市は、使わない。
create table 内訳.数えた as
with 昔の市 as(
    select e.問い,e.年,m.市のコード 地域コード,e.区分,sum(e.値) 値,bool_or(k.分かれた or e.値 is null) 欠け
    from 内訳.元 e join 内訳.今へ k on k.区域の日=e.区域の日 and k.コード=e.地域コード join 地域.市にまとめる m on m.コード=k.今のコード
    where e.地域コード not like '%000' and e.年齢の下限=-1 and not(substr(e.地域コード,3,1)='1' and right(e.地域コード,2)<>'00' and e.地域コード not in('14130','14150','40130'))
    group by all),
-- 同じ県と年が 2 つの表にある時は、市区町村の表の側を捨てる。
県 as(select 問い,年,地域コード,区分,sum(値) 値,false 欠け from 内訳.元 where 地域コード like '%000' and 年齢の下限=-1 and (資料 like '%\_県' escape '\' or 資料 like '%\_全国' escape '\' or 資料 like '%年齢と学歴%') and not(資料='国勢調査1995から2020_産業_全国' and 年<=2000) and not(資料 like '%_労働力状態_県' and 区分='総数') group by all),
年2020 as(
    select '産業' 問い,2020 年,地域コード,case when 産業='総数' then '総数' else 産業 end 区分,sum(値) 値,false 欠け from 使う where 数えた物='人' and 資料='国勢調査2020_年齢と産業' and 性='総数' and 年齢の種類='総数' and 産業 in('総数','第1次産業','第2次産業','第3次産業') and 地域コード not like '%000' group by all
    union all select '産業',2020,地域コード,case 労働力状態 when '総数' then '15歳以上' else '就業者（補った値）' end,sum(値),false from 使う where 数えた物='人' and 資料='国勢調査2020_年齢と働いているか' and 性='総数' and 年齢の種類='総数' and 労働力状態 in('総数','就業者') and 地域コード not like '%000' group by all
    union all select '配偶関係',2020,地域コード,配偶関係,sum(値),false from 使う where 数えた物='人' and 資料='国勢調査2020_年齢と配偶関係' and 性='総数' and 年齢の種類='総数' and 国籍='国籍総数' group by all
    union all select '学歴',2020,地域コード,case when 学歴 in('小学校','中学校') then '初等' when 学歴='高校・旧中' then '中等' when 学歴 in('短大・高専','大学','大学院') then '高等' when 学歴='在学者' then '在学' when 学歴='未就学者' then '未就学' else '総数' end,sum(値),false from 使う where 数えた物='人' and 資料='国勢調査2020_年齢と学歴' and 性='総数' and 年齢の種類='総数' and 学歴 not in('卒業者','卒業者の不詳','不詳') group by all),
-- 全国の配偶関係は、男と女と年齢を足す。
全国の配偶 as(select '配偶関係' 問い,年,地域コード,配偶関係 区分,sum(値) 値,false 欠け from 長い年.値 where 資料='国勢調査1920から2020_配偶関係_全国' and 値の扱い='数えた値' and 年齢の下限>=15 and 年<2020 and 性 in('男','女') and not 再掲 group by all),
-- 1940 年までの全国の 15 歳以上の人口と、1980 年からの市の 15 歳以上の人口は、年齢の表から取る。
年齢から as(
    select '産業',年,地域コード,'15歳以上',sum(値),false from 全国の配偶 where 年 in(1920,1930,1940) and 区分='総数' group by all
    union all select '産業',年,地域コード,'15歳以上',sum(値),false from 長い年.今の市町村 where 値の扱い='数えた値' and 性='総数' and 年齢の下限>=15 and 年 between 2000 and 2015 group by all)
from 昔の市 where 地域コード in(select 地域コード from 必ず.市の名簿) and not(問い<>'産業' and 年=2020)
union all from 県 where not(問い='配偶関係' and 地域コード='00000')
union all from (from 年2020 where 地域コード in(select 地域コード from 必ず.市の名簿) or 地域コード like '%000')
union all from 全国の配偶 union all from 年齢から
-- 全国の労働力状態は、県の合計。
union all select 問い,年,'00000',区分,sum(値),false from 県 where 問い='産業' and 地域コード<>'00000' and 区分 in('15歳以上','労働力の分かる人','就業者（補った値）') group by all;

-- 1940 年の表は、離別した人を死別に含めている。1935 年と 1950 年の、離別の割合の平均で分ける。
create table 内訳.離別の分け as select avg(率) 率 from (select max(値) filter(区分='離別')/sum(値) 率 from 内訳.数えた where 問い='配偶関係' and 地域コード='00000' and 年 in(1935,1950) and 区分 in('死別','離別') group by 年);
-- 分からない人を、分かっている人と同じ割合で分けた割合。働いている人の割合は、不詳の少ない書き方から順に選ぶ。
create table 内訳.節点 as
with 横 as(
    select 問い,年,地域コード,max(値) filter(区分='総数') 総数,max(値) filter(区分='15歳以上') 十五,max(値) filter(区分='労働力の分かる人') 分かる,max(値) filter(区分='就業者（補った値）') 補った from 内訳.数えた group by all having not bool_or(欠け) and max(値) filter(区分='総数' or 区分='15歳以上')>0),
県の割り増し as(select 年,地域コード 県,十五/分かる 倍 from 横 where 問い='産業' and 地域コード like '%000' and 分かる>0),
働く as(
    select w.年,w.地域コード,least(0.99,case when w.補った>0 then w.補った/w.十五 when w.分かる>0 then w.総数/w.分かる else w.総数/w.十五*coalesce(u.倍,1) end) 率,w.総数,w.十五 from 横 w left join 県の割り増し u on u.年=w.年 and u.県=substr(w.地域コード,1,2)||'000' and w.分かる is null where 問い='産業' and w.総数>0 and w.十五>0),
-- 市の 2015 年は、県の公式に補った値と、県の数えた値の比で直す。
直し as(select a.年,a.地域コード 県,(a.補った/a.十五)/(a.総数/a.十五) 倍 from 横 a where 問い='産業' and 年=2015 and 地域コード like '%000'),
率 as(select w.年,w.地域コード,least(0.99,case when w.年=2015 and w.地域コード not like '%000' then w.総数/w.十五*coalesce(n.倍,1) else w.率 end) 率,w.十五 from 働く w left join 直し n on n.年=w.年 and n.県=substr(w.地域コード,1,2)||'000'),
部門 as(select n.*,n.値/sum(n.値) over(partition by n.年,n.地域コード) 部門の割合 from 内訳.数えた n where 問い='産業' and 区分 like '第%次産業' and not 欠け)
select '産業' 問い,b.年,b.地域コード,b.区分,b.部門の割合*r.率 割合,b.値 生,r.十五 総数 from 部門 b join 率 r using(年,地域コード)
union all select '産業',年,地域コード,'働いていない',1-率,null,十五 from 率 where (年,地域コード) in(select 年,地域コード from 部門)
union all select 問い,年,地域コード,区分,割合*case when 問い='配偶関係' and 年=1940 and 区分='死別' then 1-(select 率 from 内訳.離別の分け) else 1 end,case when 問い='配偶関係' and 年=1940 and 区分='死別' then null else 生 end,総数 from (select n.問い,n.年,n.地域コード,n.区分,n.値/sum(n.値) over(partition by n.問い,n.年,n.地域コード) 割合,n.値 生,w.総数 from 内訳.数えた n join 横 w using(問い,年,地域コード) where n.問い<>'産業' and n.区分<>'総数' and not(n.問い='配偶関係' and n.年=1940 and n.区分='離別'))
union all select '配偶関係',1940,'00000','離別',(select 率 from 内訳.離別の分け)*max(値) filter(区分='死別')/sum(値),null,sum(値) from 内訳.数えた where 問い='配偶関係' and 年=1940 and 地域コード='00000' and 区分 not in('総数','離別');
-- 分からない人の割合。産業は、労働力状態が分からない人と、働いているが産業が分からない人を足す。市の労働力状態の不詳は、県と同じ割合と見る。
create table 内訳.不詳 as
with 分類 as(select 年,地域コード,1-sum(値) filter(区分<>'総数')/max(値) filter(区分='総数') 率 from 内訳.数えた where 問い='産業' and (区分='総数' or 区分 like '第%次産業') group by all having max(値) filter(区分='総数')>0),
状態 as(select 年,地域コード,1-max(値) filter(区分='労働力の分かる人')/max(値) filter(区分='15歳以上') 率 from 内訳.数えた where 問い='産業' and 地域コード like '%000' group by all)
select '産業' 問い,b.年,b.地域コード,greatest(0,1-(1-greatest(0,b.率))*(1-greatest(0,coalesce(j.率,0)))) 率 from 分類 b left join 状態 j on j.年=b.年 and j.地域コード=case when b.地域コード like '%000' then b.地域コード else substr(b.地域コード,1,2)||'000' end
union all select 問い,年,地域コード,greatest(0,1-sum(生)/any_value(総数)) from 内訳.節点 where 問い<>'産業' group by all having count(生)=count(*)
union all select '配偶関係',1940,'00000',0;
-- 県の産業の表は 1980 年からしかない。働いている人の割合だけは、1950 年から分かる。
create table 内訳.昔の働く率 as select 年,地域コード,least(0.99,max(値) filter(区分='総数_就業')/max(値) filter(区分='労働力の分かる人')) 率 from (select 年,地域コード,case when 区分='総数' then '総数_就業' else 区分 end 区分,sum(値) 値 from 内訳.元 where 資料='国勢調査1950から2020_労働力状態_県' group by all) where 年<1980 group by all;

-- 1955 年までの全国の学歴。1960 年に数えた人を、生まれた年でたどって若くする。例えば 1960 年に 55～59 歳だった人は、1930 年に 25～29 歳だった。
-- 24 歳までは、まだ在学中の人がいる。1960 年の、在学中の人と、後で中等や高等を卒業した人の比を使う。
create macro 内訳.若くした学歴(基の年) as table
with 数 as(select 年,年齢の下限 齢,max(値) filter(区分='総数') 全部,max(値) filter(区分='初等') 初,max(値) filter(区分='中等') 中,max(値) filter(区分='高等') 高,max(値) filter(区分='在学') 在,max(値) filter(区分='未就学') 未 from (select * exclude(値),coalesce(値,0) 値 from 内訳.元 where 資料 like '%年齢と学歴_全国' and 年齢の下限>=0) where 年 in(基の年,基の年+10) group by all),
割 as(select 年,齢,初/s 初,中/s 中,高/s 高,在/s 在,未/s 未 from (select *,初+中+高+在+未 s from 数)),
比 as(select a.在/(c.中+c.高) 十代在,a.中/(c.中+c.高) 十代中,b.在/d.高 二十在,b.高/d.高 二十高 from 割 a,割 b,割 c,割 d where a.年=基の年 and a.齢=15 and b.年=基の年 and b.齢=20 and c.年=基の年+10 and c.齢=25 and d.年=基の年+10 and d.齢=30),
人 as(select 年,年齢の下限 齢,sum(値) 人 from 長い年.値 where 資料='国勢調査1920から2020_配偶関係_全国' and 値の扱い='数えた値' and 配偶関係='総数' and 性 in('男','女') and 年齢の下限>=15 and 年<基の年 and not 再掲 group by all),
-- 在学中の人は、その後に高等を卒業したと見る。
後 as(select h.年,h.齢,h.人,c.初,c.中,c.高+c.在 高,c.未 from 人 h join 割 c on c.年=基の年 and c.齢=least(h.齢+基の年-h.年,(select max(齢) from 割 where 年=基の年))),
分け as(
    select 年,齢,人,未,case when 齢=15 then 1-未-least(1-未,(中+高)*(十代在+十代中)) else 初 end 初,
        case when 齢=15 then least(1-未,(中+高)*(十代在+十代中))*十代中/(十代在+十代中) when 齢=20 then greatest(0,中+高-高*(二十在+二十高)) else 中 end 中,
        case when 齢=15 then 0 when 齢=20 then 高*二十高 else 高 end 高,
        case when 齢=15 then least(1-未,(中+高)*(十代在+十代中))*十代在/(十代在+十代中) when 齢=20 then 高*二十在 else 0 end 在 from 後,比),
和 as(select 年,sum(人*初) 初,sum(人*中) 中,sum(人*高) 高,sum(人*在) 在,sum(人*未) 未 from 分け group by 年),
縦 as(select 年,unnest(['初等','中等','高等','在学','未就学']) 区分,unnest([初,中,高,在,未]) 値 from 和)
select 年,区分,値/sum(値) over(partition by 年) 割合 from 縦;

create macro 内訳.伸ばす(p) as ln(greatest(1e-5,least(1-1e-5,p))/(1-greatest(1e-5,least(1-1e-5,p))));
create macro 内訳.縮める(x) as 1/(1+exp(-x));

create table 内訳.年の目 as select 年::integer 年 from range(1920,2025,5) t(年);
-- 全国の、5 年ごとの割合。表のない年は、前と後の間を直線でつなぐ。
create table 内訳.全国 as
with 点 as(select 問い,年,区分,割合,'表' 元 from 内訳.節点 where 地域コード='00000' and not(問い='学歴' and 年<1960) union all select '学歴',年,区分,割合,'若くした' from 内訳.若くした学歴(1960)),
組 as(select y.年 目,k.問い,k.区分,(select max(年) from 点 p where p.問い=k.問い and p.年<=y.年) 前,(select min(年) from 点 p where p.問い=k.問い and p.年>=y.年) 後 from 内訳.年の目 y,内訳.区分 k)
select g.目 年,g.問い,g.区分,case when g.前=g.後 then a.割合 else a.割合+(b.割合-a.割合)*(g.目-g.前)/(g.後-g.前) end 割合,case when g.前<>g.後 then 'つないだ' else a.元 end 元,least(g.目-g.前,g.後-g.目) 離れ
from 組 g join 点 a on a.問い=g.問い and a.区分=g.区分 and a.年=g.前 join 点 b on b.問い=g.問い and b.区分=g.区分 and b.年=g.後;

-- 上の地域（市なら県、県なら全国）の割合に、上の地域との違いを掛け、和を 1 に直す。違いは、表のある年の間は直線でつなぎ、その外では一番近い年のまま。
create macro 内訳.違い(割合,親の割合) as ln(greatest(割合,1e-5)/greatest(親の割合,1e-5));
create table 内訳.県 as
with 違い as(select s.問い,s.地域コード,s.年,s.区分,内訳.違い(s.割合,n.割合) 違 from 内訳.節点 s join 内訳.全国 n using(問い,年,区分) where s.地域コード like '%000' and s.地域コード<>'00000'),
ある年 as(select distinct 問い,地域コード,年 from 違い),
組 as(select r.問い,r.地域コード,y.年 目,max(r.年) filter(r.年<=y.年) 前,min(r.年) filter(r.年>=y.年) 後 from ある年 r,内訳.年の目 y group by all),
当て as(
    select g.問い,g.地域コード,g.目 年,n.区分,n.割合*exp(case when g.前 is null or g.前=g.後 then b.違 when g.後 is null then a.違 else a.違+(b.違-a.違)*(g.目-g.前)/(g.後-g.前) end) 重み,least(coalesce(g.目-g.前,999),coalesce(g.後-g.目,999)) 離れ
    from 組 g join 内訳.全国 n on n.問い=g.問い and n.年=g.目 left join 違い a on a.問い=g.問い and a.地域コード=g.地域コード and a.年=g.前 and a.区分=n.区分 left join 違い b on b.問い=g.問い and b.地域コード=g.地域コード and b.年=g.後 and b.区分=n.区分),
割 as(select *,重み/sum(重み) over(partition by 問い,地域コード,年) p from 当て),
-- 1950 年から 1975 年までの県の、働いている人の割合は、数えた値に合わせる。
合わせた as(select d.*,case when r.率 is null then d.p when d.区分='働いていない' then 1-r.率 else d.p*r.率/sum(d.p) filter(d.区分<>'働いていない') over(partition by d.問い,d.地域コード,d.年) end q,r.率 is not null 率あり from 割 d left join 内訳.昔の働く率 r on d.問い='産業' and r.年=d.年 and r.地域コード=d.地域コード)
select 問い,地域コード,年,区分,q 割合,離れ,率あり from 合わせた;

create table 内訳.市 as
with 違い as(select s.問い,s.地域コード,s.年,s.区分,内訳.違い(s.割合,k.割合) 違 from 内訳.節点 s join 必ず.市の名簿 m using(地域コード) join 内訳.県 k on k.問い=s.問い and k.地域コード=m.県 and k.年=s.年 and k.区分=s.区分),
ある年 as(select distinct 問い,地域コード,年 from 違い),
組 as(select r.問い,r.地域コード,m.県,y.年 目,max(r.年) filter(r.年<=y.年) 前,min(r.年) filter(r.年>=y.年) 後 from ある年 r join 必ず.市の名簿 m using(地域コード),内訳.年の目 y group by all),
当て as(
    select g.問い,g.地域コード,g.県,g.目 年,n.区分,n.割合*exp(case when g.前 is null or g.前=g.後 then b.違 when g.後 is null then a.違 else a.違+(b.違-a.違)*(g.目-g.前)/(g.後-g.前) end) 重み,least(coalesce(g.目-g.前,999),coalesce(g.後-g.目,999)) 離れ
    from 組 g join 内訳.県 n on n.問い=g.問い and n.年=g.目 and n.地域コード=g.県 left join 違い a on a.問い=g.問い and a.地域コード=g.地域コード and a.年=g.前 and a.区分=n.区分 left join 違い b on b.問い=g.問い and b.地域コード=g.地域コード and b.年=g.後 and b.区分=n.区分)
select 問い,地域コード,県,年,区分,重み/sum(重み) over(partition by 問い,地域コード,年) 割合,離れ from 当て;

-- 幅。表のある年どうしで、片方の年を隠して当て、本当の割合との違いを、伸ばした目盛り（割合 p を、p と残りの比の対数にした物）で測る。
create macro 内訳.級(人) as case when 人<10000 then 0 when 人<100000 then 1 else 2 end;
create table 内訳.試し as
with 市の試し as(
    select '市の違い' 種類,a.問い,a.地域コード,a.区分,a.年 当てる年,b.年 基の年,b.総数 人,a.割合 本当,b.割合/greatest(kb.割合,1e-5)*ka.割合 重み
    from 内訳.節点 a join 内訳.節点 b on b.問い=a.問い and b.地域コード=a.地域コード and b.区分=a.区分 and b.年<>a.年 join 必ず.市の名簿 m on m.地域コード=a.地域コード join 内訳.県 ka on ka.問い=a.問い and ka.地域コード=m.県 and ka.年=a.年 and ka.区分=a.区分 join 内訳.県 kb on kb.問い=a.問い and kb.地域コード=m.県 and kb.年=b.年 and kb.区分=a.区分),
県の試し as(
    select '県の違い',a.問い,a.地域コード,a.区分,a.年,b.年,b.総数,a.割合,b.割合/greatest(nb.割合,1e-5)*na.割合
    from 内訳.節点 a join 内訳.節点 b on b.問い=a.問い and b.地域コード=a.地域コード and b.区分=a.区分 and b.年<>a.年 join 内訳.全国 na on na.問い=a.問い and na.年=a.年 and na.区分=a.区分 join 内訳.全国 nb on nb.問い=a.問い and nb.年=b.年 and nb.区分=a.区分
    where a.地域コード like '%000' and a.地域コード<>'00000'),
国の試し as(select '国の動き',a.問い,'00000',a.区分,a.年,b.年,1e8,a.割合,b.割合 from 内訳.全国 a join 内訳.全国 b on b.問い=a.問い and b.区分=a.区分 and b.年<>a.年 where a.元='表' and b.元='表'),
若い試し as(select '若くした学歴','学歴','00000',n.区分,n.年,t.基,1e8,n.割合,t.割合 from (select 1970 基,* from 内訳.若くした学歴(1970) union all select 1980,* from 内訳.若くした学歴(1980) union all select 1990,* from 内訳.若くした学歴(1990)) t join 内訳.全国 n on n.問い='学歴' and n.元='表' and n.年=t.年 and n.区分=t.区分),
間の試し as(
    select '国の間',m.問い,'00000',m.区分,m.年,a.年,1e8,m.割合,(a.割合*(b.年-m.年)+b.割合*(m.年-a.年))/(b.年-a.年) from 内訳.全国 m join 内訳.全国 a on a.問い=m.問い and a.区分=m.区分 and a.年=m.年-10 join 内訳.全国 b on b.問い=m.問い and b.区分=m.区分 and b.年=m.年+10 where m.元='表' and a.元='表' and b.元='表'),
全部 as(from 市の試し union all from 県の試し union all from 国の試し union all from 若い試し union all from 間の試し)
select 種類,問い,地域コード,区分,abs(当てる年-基の年) 離れ,当てる年,基の年,人,本当,重み/sum(重み) over(partition by 種類,問い,地域コード,当てる年,基の年) 当て from 全部;

create table 内訳.幅 as
with 差 as(select 種類,問い,区分,case when 種類='市の違い' then 内訳.級(人) else 0 end 級,離れ,内訳.伸ばす(本当)-内訳.伸ばす(当て) d from 内訳.試し),
-- 国は 1 つしかないので、一番大きい外れを、上と下の両方に使う。
分位 as(select 種類,問い,区分,級,離れ,count(*) 数,case when 種類 like '%の違い' then quantile_cont(d,0.05) else -max(abs(d)) end 下,case when 種類 like '%の違い' then quantile_cont(d,0.95) else max(abs(d)) end 上 from 差 group by 種類,問い,区分,級,離れ),
並べた as(select 種類,問い,区分,級,離れ,数,min(least(下,0)) over w 下,max(greatest(上,0)) over w 上,max(離れ) over(partition by 種類,問い,区分,級) 最大 from 分位 window w as(partition by 種類,問い,区分,級 order by 離れ)),
引く as(select distinct 種類,問い,区分,級,最大,d::integer 離れ,least(最大,d) 使う from 並べた,range(1,301) t(d))
select q.種類,q.問い,q.区分,q.級,q.離れ,o.下*sqrt(q.離れ/least(q.離れ,q.最大)) 下,o.上*sqrt(q.離れ/least(q.離れ,q.最大)) 上 from 引く q asof join 並べた o on o.種類=q.種類 and o.問い=q.問い and o.区分=q.区分 and o.級=q.級 and o.離れ>=q.使う;

-- 半分の地域で測った幅に、残りの半分の地域の本当の値が入る割合。90% に近ければよい。
create view 内訳.幅の確かめ as
with 半 as(select *,hash(地域コード)%2 組,内訳.伸ばす(本当)-内訳.伸ばす(当て) d,case when 種類='市の違い' then 内訳.級(人) else 0 end 級 from 内訳.試し where 種類 in('市の違い','県の違い')),
幅 as(select 種類,問い,区分,級,離れ,組,quantile_cont(d,0.05) 下,quantile_cont(d,0.95) 上 from 半 group by all)
select h.種類,h.問い,count(*) 試した数,round(100*avg((h.d between w.下 and w.上)::integer),1) 入る割合,round(100*median(abs(本当-当て)),2) 外れの真ん中 from 半 h join 幅 w on w.種類=h.種類 and w.問い=h.問い and w.区分=h.区分 and w.級=h.級 and w.離れ=h.離れ and w.組<>h.組 group by all order by all;

-- 5 年ごとの答え。割合の幅は、伸ばした目盛りの上で、二乗して足して平方根にする。
create table 内訳.支点 as
with 値 as(
    select 問い,'00000' 地域コード,'00000' 親,年,区分,割合,0 離れ,0 県の離れ,false 率あり from 内訳.全国
    union all select 問い,地域コード,地域コード,年,区分,割合,0,離れ,率あり from 内訳.県
    union all select c.問い,c.地域コード,c.県,c.年,c.区分,c.割合,c.離れ,case when c.離れ=0 then 0 else k.離れ end,k.率あり from 内訳.市 c join 内訳.県 k on k.問い=c.問い and k.地域コード=c.県 and k.年=c.年 and k.区分=c.区分),
人口 as(select 地域コード,年,sum(値) 十五 from 必ず.支点 where 性='総数' and 年齢 in('15～64歳','65歳以上') group by all),
印 as(select v.*,p.十五,n.元 国の元,n.離れ 国の離れ,(v.離れ>0 or v.県の離れ>0 or v.地域コード='00000') 国による from 値 v join 人口 p using(地域コード,年) join 内訳.全国 n using(問い,年,区分)),
足した as(
    select i.*,coalesce(c.下,0) 市下,coalesce(c.上,0) 市上,coalesce(k.下,0)*case when 率あり and i.区分='働いていない' then 0 else 1 end 県下,coalesce(k.上,0)*case when 率あり and i.区分='働いていない' then 0 else 1 end 県上,
        case when 国による then coalesce(g.下,w.下,0) else 0 end 国下,case when 国による then coalesce(g.上,w.上,0) else 0 end 国上
    from 印 i left join 内訳.幅 c on c.種類='市の違い' and c.問い=i.問い and c.区分=i.区分 and c.級=内訳.級(i.十五) and c.離れ=i.離れ
        left join 内訳.幅 k on k.種類='県の違い' and k.問い=i.問い and k.区分=i.区分 and k.離れ=i.県の離れ
        left join 内訳.幅 w on w.種類='若くした学歴' and i.国の元='若くした' and w.問い=i.問い and w.区分=i.区分 and w.離れ=1960-i.年
        left join 内訳.幅 g on g.種類='国の間' and i.国の元='つないだ' and g.問い=i.問い and g.区分=i.区分 and g.離れ=10)
select a.問い,a.地域コード,a.年,a.区分,a.割合,a.割合*a.十五 値,
    -- 分からない人は、その区分に入る見込みが、分かっている人の 2 倍か半分までかたよると仮定する。
    case when s.割合 is not null then a.十五*((1-u.率)*a.割合+u.率*a.割合/(2-a.割合)) else a.十五*内訳.縮める(内訳.伸ばす(a.割合)-sqrt(市下*市下+県下*県下+国下*国下)) end 下,
    case when s.割合 is not null then a.十五*((1-u.率)*a.割合+u.率*2*a.割合/(1+a.割合)) else a.十五*内訳.縮める(内訳.伸ばす(a.割合)+sqrt(市上*市上+県上*県上+国上*国上)) end 上,
    s.割合 is not null 表,
    case when s.割合 is not null and s.生 is not null and abs(s.生-a.割合*a.十五)<=0.5 and u.率=0 then '元の値' else '近い材料' end 段,
    case when s.割合 is not null then case when s.生 is not null and abs(s.生-a.割合*a.十五)<=0.5 and u.率=0 then '国勢調査の値' else '国勢調査の値。分からない人を、分かっている人と同じ割合で分けた' end
        when a.地域コード='00000' then case 国の元 when '若くした' then '1960 年に数えた人の学歴を、生まれた年でたどって若くした' else '前後の国勢調査の間を直線でつないだ' end
        when a.地域コード like '%000' then '全国の割合に、'||a.県の離れ||' 年離れた国勢調査での、県と全国の違いを掛けた'||case when 率あり then '。働いている人の割合は、その年の県の値に合わせた' else '' end
        else case when a.県の離れ=0 then '県の割合' else '県の割合（全国から求めた物）' end||'に、'||a.離れ||' 年離れた国勢調査での、市と県の違いを掛けた' end 方法
from 足した a left join 内訳.節点 s on s.問い=a.問い and s.地域コード=a.地域コード and s.年=a.年 and s.区分=a.区分 and a.離れ=0 and a.県の離れ=0 and not(a.地域コード='00000' and a.国の元<>'表')
    left join 内訳.不詳 u on u.問い=a.問い and u.地域コード=a.地域コード and u.年=a.年;

-- 窓口。1920 年より前は 1920 年の割合、2020 年より後は 2020 年の割合のままとし、全国の割合が動いた幅で広げる。
create macro 必ず.印の前の内訳(問う地域,問う年) as table
with 合う as(select 地域コード from 必ず.地域の名 where 地域コード=問う地域 or 地域名=問う地域 or 地域コード='00000' and 問う地域 in('JPN','Japan','全国')),
端 as(select least(2020,greatest(1920,問う年-((問う年%5)+5)%5)) 前,least(2020,greatest(1920,case when 問う年%5=0 then 問う年 else 問う年-問う年%5+5 end)) 後,greatest(1920-問う年,問う年-2020,0) 外),
人口 as(select 地域コード,sum(値) 値,sum(下) 下,sum(上) 上,any_value(段) 段 from 必ず.その年の日本(問う年) where 性='総数' and 年齢 in('15～64歳','65歳以上') and 地域コード in(select 地域コード from 合う) group by 地域コード),
割 as(
    select a.問い,a.地域コード,a.区分,e.外,e.前,e.後,case when e.前=e.後 then a.割合 else a.割合+(b.割合-a.割合)*(問う年-e.前)/(e.後-e.前) end p,a.段,a.方法,a.値 点の値,a.下 点の下,a.上 点の上,a.表 and b.表 両方,
        greatest(内訳.伸ばす(a.割合)-内訳.伸ばす(a.下/(a.値/a.割合)),内訳.伸ばす(b.割合)-内訳.伸ばす(b.下/(b.値/b.割合))) 下幅,greatest(内訳.伸ばす(a.上/(a.値/a.割合))-内訳.伸ばす(a.割合),内訳.伸ばす(b.上/(b.値/b.割合))-内訳.伸ばす(b.割合)) 上幅
    from 端 e join 内訳.支点 a on a.年=e.前 join 内訳.支点 b on b.年=e.後 and b.問い=a.問い and b.地域コード=a.地域コード and b.区分=a.区分 where a.地域コード in(select 地域コード from 合う) and a.割合>0 and b.割合>0),
幅 as(
    select r.*,sqrt(下幅*下幅+coalesce(g.下*g.下,0)+coalesce(d.下*d.下,0)) 下全,sqrt(上幅*上幅+coalesce(g.上*g.上,0)+coalesce(d.上*d.上,0)) 上全
    from 割 r left join 内訳.幅 g on g.種類='国の動き' and g.問い=r.問い and g.区分=r.区分 and g.離れ=r.外
        -- 5 年の節の間の年と、表の外の年は、その地域だけの動きの分も広げる。
        left join 内訳.幅 d on r.地域コード<>'00000' and (r.外>0 or r.前<>r.後) and d.種類=case when r.地域コード like '%000' then '県の違い' else '市の違い' end and d.問い=r.問い and d.区分=r.区分 and d.級=case when r.地域コード like '%000' then 0 else 内訳.級(r.点の値/r.p) end and d.離れ=case when r.外>0 then r.外 else 5 end),
出た as(
    select w.地域コード,n.地域名,問う年::integer 年,w.問い,k.順,w.区分,k.説明,round(h.値*w.p)::bigint 値,round(w.p*100,2) 百分率,
        round(case when w.前=w.後 and w.外=0 then w.点の下 else h.値*w.p*exp(-sqrt(pow(ln(h.値/greatest(h.下,1)),2)+pow(ln(w.p/内訳.縮める(内訳.伸ばす(w.p)-w.下全)),2))) end)::bigint 下,
        round(case when w.前=w.後 and w.外=0 then w.点の上 else least(h.上,h.値*w.p*exp(sqrt(pow(ln(greatest(h.上,1)/h.値),2)+pow(ln(内訳.縮める(内訳.伸ばす(w.p)+w.上全)/w.p),2)))) end)::bigint 上,
        case when w.外>0 and 問う年>2020 then '見通し' when w.外>0 then '遠い材料' when w.前<>w.後 then '近い材料' else w.段 end 段,
        case when w.外>0 and 問う年>2020 then '2020 年の割合のまま。人口は見通し' when w.外>0 then '1920 年の割合のまま。人口は復元' when w.前<>w.後 then '前後の 5 年ごとの割合の間を直線でつないだ' else w.方法 end 方法
    from 幅 w join 人口 h using(地域コード) join 必ず.地域の名 n using(地域コード) join 内訳.区分 k on k.問い=w.問い and k.区分=w.区分
    -- 学校の仕組みができたのは 1872 年。産業と配偶関係も、数えた一番古い年は 1920 年なので、1872 年より前は答えない。学歴は、たどれる 1920 年より前は答えない。
    where 問う年 between case when w.問い='学歴' then 1920 else 1872 end and 2100 and h.値>0)
select * exclude(順) from (from 出た union all
select 問う地域,問う地域,問う年::integer,q.問い,0,null,null,null,null,null,null,
    case when exists(from 封印した名 where 名=問う地域) then '封印している' else '材料がない' end,
    case when exists(from 封印した名 where 名=問う地域) then '最後の採点まで中を見ない市なので、値を返さない' when not exists(from 合う) then '分かれ方を答えられるのは、日本の全国、県、市町村だけ' when exists(from 人口 where 値=0) then 'その年に、15 歳以上の人がいない' when q.問い='学歴' then '学歴を答えられるのは、1920 年から 2100 年まで' else '答えられるのは、1872 年から 2100 年まで' end
from (select distinct 問い from 内訳.区分) q where not exists(from 出た o where o.問い=q.問い)) order by 地域コード,問い,順;

-- 検算。
create view 内訳.止まる理由 as
select '分かれ方: 割合の和が 1 でない所が '||count(*)||' ある' 内容 from (select 1 from 内訳.支点 group by 問い,地域コード,年 having abs(sum(割合)-1)>1e-6 or count(*)<>any_value(case 問い when '学歴' then 5 else 4 end)) having count(*)>0
union all select '分かれ方: '||問い||'の地域の数が '||count(distinct 地域コード)||' で、名簿と違う' from 内訳.支点 group by 問い having count(distinct 地域コード)<>(select count(*) from 必ず.地域の名)
union all select '分かれ方: 値が幅の外にある所が '||count(*)||' ある' from 内訳.支点 where 値<下-0.5 or 値>上+0.5 or 値 is null or 下 is null or 上 is null having count(*)>0
union all select '分かれ方: 元の値と違うのに、元の値と書いた所がある' where exists(from 内訳.支点 p left join 内訳.節点 s using(問い,地域コード,年,区分) where p.段='元の値' and (s.生 is null or abs(s.生-p.値)>0.5))
-- 隠した市のある県を除いて、数えた人の市の和が県と合うこと。県の境をまたいだ合併は、0.6% まで許す。2005 年の産業は、県の表だけが新しい分類で数え直してあるので、比べない。
union all select '分かれ方: '||問い||' '||年||' 年に、市の和が県と違う県が '||count(*)||' ある' from (
    select c.問い,c.年,m.県,c.区分,sum(c.値) 和,any_value(k.値) 県の値 from 内訳.数えた c join 必ず.市の名簿 m using(地域コード) join (select 問い,年,地域コード 県,区分,max(値) 値 from 内訳.数えた where 地域コード like '%000' group by all) k on k.問い=c.問い and k.年=c.年 and k.県=m.県 and k.区分=c.区分 where m.県<>'23000' and not(c.問い='産業' and c.年=2005) and c.区分 not in('15歳以上','就業者（補った値）') group by all having not bool_or(c.欠け) and count(*)=(select count(*) from 必ず.市の名簿 x where x.県=m.県)) where abs(和/nullif(県の値,0)-1)>0.006 and abs(和-県の値)>200 group by 問い,年
union all select '分かれ方: 県の和が全国と違う所が '||count(*)||' ある' from (select 問い,年,区分,sum(値) filter(地域コード<>'00000') 和,max(値) filter(地域コード='00000') 国 from 内訳.数えた where 地域コード like '%000' and 年>=1980 group by all) where 和 is not null and 国 is not null and abs(和/国-1)>0.001 having count(*)>0;
