SELECT
    Author,
    Content,

    COUNT(*) OVER (
        PARTITION BY Author
        ORDER BY CreatedAt, Id
        ROWS BETWEEN UNBOUNDED PRECEDING AND CURRENT ROW
    ) AS Running_Count,

    DATEDIFF(
        DAY,
        LAG(CreatedAt) OVER (
            PARTITION BY Author
            ORDER BY CreatedAt, Id
        ),
        CreatedAt
    ) AS GapInDays

FROM Quotes
WHERE IsDeleted = 0
ORDER BY Author, CreatedAt, Id;