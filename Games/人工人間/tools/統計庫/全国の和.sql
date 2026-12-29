-- 保管場所の中だけで動かす。出すのは、調べた組の数と、合わない組の数だけ。
with 地域 as(
    select コード,段 from 全.地域.市区町村 union all select distinct 地域コード,'市町村' from 元 where 地域コード not in(select コード from 全.地域.市区町村)
),
数 as(
    select e.資料,e.地域コード コード,k.番号,case when e.文字='-' then 0 else try_cast(replace(e.文字,',','') as double) end 値
    from 元 e join 全.鍵 k on k.資料=e.資料 and k.元の鍵=e.鍵 and k.列=e.列 where k.数えた物 in('人','世帯') and e.文字<>''
),
組 as(
    select 資料,'市区町村の和と県' 段,substr(コード,1,2) 上,番号,sum(値) filter(段 in('市町村','政令指定都市','特別区部')) 下の和,max(値) filter(段='都道府県') 上の値 from 数 join 地域 using(コード) where 段<>'全国' group by all
    union all
    select 資料,'県の和と全国','',番号,sum(値) filter(段='都道府県'),max(値) filter(段='全国') from 数 join 地域 using(コード) group by all
)
select 資料,段,count(*),count(*) filter(下の和 is distinct from 上の値) from 組 group by 資料,段 order by 資料,段
