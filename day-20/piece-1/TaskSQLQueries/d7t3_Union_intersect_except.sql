use QuotesApi;

CREATE TABLE Tags (
    Id INT IDENTITY(1,1) PRIMARY KEY,
    TagName VARCHAR(50) NOT NULL UNIQUE
);

CREATE TABLE QuoteTag (
    QuoteId INT NOT NULL,
    TagId INT NOT NULL,

    PRIMARY KEY (QuoteId, TagId),

    FOREIGN KEY (QuoteId) REFERENCES Quotes(Id),
    FOREIGN KEY (TagId) REFERENCES Tags(Id)
);

INSERT INTO Tags (TagName)
VALUES
('classic'),
('modern'),
('motivation'),
('success'),
('discipline'),
('learning'),
('productivity'),
('wisdom');

INSERT INTO QuoteTag (QuoteId, TagId)
VALUES
-- Quote 1
(1, 1),
(1, 3),

-- Quote 2
(2, 2),
(2, 4),

-- Quote 3
(3, 1),
(3, 4),

-- Quote 4
(4, 2),
(4, 6),

-- Quote 5
(5, 3),
(5, 6),

-- Quote 6
(6, 5),
(6, 7),

-- Quote 7
(7, 1),
(7, 5),

-- Quote 8
(8, 2),
(8, 7),

-- Quote 9
(9, 4),
(9, 8);

select * from tags;
select * from quotetag;

--Authors with quotes but no tags

SELECT DISTINCT Author
FROM Quotes
WHERE IsDeleted = 0

EXCEPT

SELECT DISTINCT q.Author
FROM Quotes q
INNER JOIN QuoteTag qt ON q.Id = qt.QuoteId
WHERE q.IsDeleted = 0;

--Authors in both classic and modern sets

SELECT q.Author
FROM Quotes q
INNER JOIN QuoteTag qt ON q.Id = qt.QuoteId
INNER JOIN Tags t ON qt.TagId = t.Id
WHERE t.TagName = 'classic'
AND q.IsDeleted = 0

INTERSECT

SELECT q.Author
FROM Quotes q
INNER JOIN QuoteTag qt ON q.Id = qt.QuoteId
INNER JOIN Tags t ON qt.TagId = t.Id
WHERE t.TagName = 'modern'
AND q.IsDeleted = 0;

--Combined distinct tag list

SELECT TagName
FROM Tags
WHERE TagName = 'motivation'

UNION

SELECT TagName
FROM Tags
WHERE TagName = 'learning';

