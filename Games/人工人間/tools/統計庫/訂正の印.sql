-- 直しを重ねない物（前）と比べて、変わった所を控える。足し算の端数の違いは数えない。
create macro 訂正.違う(今,昔,目) as abs(coalesce(今,-1)-coalesce(昔,-1))>目*greatest(1,abs(coalesce(昔,0)));
insert into 訂正.効いた
select '人口',年,地域コード,性,年齢,b.値 from 必ず.支点 a join 前.必ず.支点 b using(地域コード,年,性,年齢) where 訂正.違う(a.値,b.値,1e-6)
union all select 問い,年,地域コード,区分,null,b.値 from 内訳.支点 a join 前.内訳.支点 b using(問い,地域コード,年,区分) where 訂正.違う(a.値,b.値,1e-6)
union all select '出来事',年,地域コード,何,null,coalesce(b.値,-1) from 出来事.数えた a left join 前.出来事.数えた b using(何,年,地域コード) where 訂正.違う(a.値,b.値,1e-6)
union all select '出来事',年,地域コード,'寿命（'||replace(性,'総数','男女の平均')||'）',null,b.値 from 出来事.寿命 a join 前.出来事.寿命 b using(年,地域コード,性) where 訂正.違う(a.値,b.値,1e-9)
union all select '世帯',年,地域コード,何,null,case when 何='所得' then b.差 else b.値 end from 出来事.家の差 a join 前.出来事.家の差 b using(何,年,地域コード) where 訂正.違う(coalesce(a.値,a.差),coalesce(b.値,b.差),1e-9);
