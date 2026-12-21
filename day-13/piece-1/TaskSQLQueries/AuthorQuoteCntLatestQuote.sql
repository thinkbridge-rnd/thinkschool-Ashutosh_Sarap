with authorstats as (
    select author, 
    count(*) as Quote_cnt, 
    max(createdat) as LatestQuoteAddedAt
    from Quotes
    where isdeleted=0
    group by author
)
select a.author, a.Quote_cnt, q.content
from authorstats a 
inner join Quotes q 
on a.Author = q.Author 
   and a.LatestQuoteAddedAt=q.createdat 
   and q.IsDeleted=0