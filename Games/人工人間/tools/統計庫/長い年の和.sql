-- 保管場所の中だけで動かす。出すのは、調べた組の数と、合わない組の数だけ。
with 数 as(
    select 年,扱い,地域コード コード,性,年齢,case when 文字='-' then 0 else try_cast(文字 as bigint) end 値,
        case when 地域コード like '%000' then '県' when substr(地域コード,3,1)='1' and 地域名 like '%区' then '区' else '市町村' end 段
    from 元の長い年 where 資料 like '%年齢3区分%'
),
組 as(
    select 年,扱い,substr(コード,1,2) 県,性,年齢,sum(値) filter(段='市町村') 下の和,max(値) filter(段='県') 上の値 from 数 where 段<>'区' group by all
)
select '長い年の年齢 3 区分','市区町村の和と県',count(*),count(*) filter(下の和 is distinct from 上の値) from 組
union all
-- 2020 年の県ごとにまとめ直しても、全国の人口は変わらない。
select '長い年の年齢 3 区分','2020 年の市町村にまとめ直した和と全国',count(*),count(*) filter(甲 is distinct from 乙) from (
    select 年,扱い,性,年齢,sum(値) filter(段='市町村' and (コード='23206' or exists(select 1 from 全.地域.今へ k where k.年=数.年 and k.コード=数.コード and not k.分かれた))) + coalesce(sum(値) filter(段='市町村' and exists(select 1 from 全.地域.今へ k where k.年=数.年 and k.コード=数.コード and k.分かれた)),0) 甲,sum(値) filter(段='県') 乙 from 数 group by all)
