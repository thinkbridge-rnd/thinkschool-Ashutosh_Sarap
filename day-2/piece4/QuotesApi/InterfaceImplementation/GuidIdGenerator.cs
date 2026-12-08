using QuotesApi.Interfaces;

namespace QuotesApi.InterfaceImplementation;

//Demo transient service: not used anywhere yet. Stateless and cheap to create,
//so a new instance per resolution costs nothing and there is nothing to share.
public class GuidIdGenerator : IIdGenerator
{
    public Guid NewId()
    {
        return Guid.NewGuid();
    }
}
