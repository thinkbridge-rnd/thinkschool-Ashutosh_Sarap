namespace QuotesApi.BackgroundJobs;

//Carries only the id: the EF entity belongs to the request's DbContext, which is gone when the job runs
public sealed record QuoteCreatedJob(int QuoteId);
