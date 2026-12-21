using QuotesApi.Interfaces;

namespace QuotesApi.InterfaceImplementation;

//Transient service, used for refresh token FamilyIds. Stateless and cheap to create,
//so a new instance per resolution costs nothing and there is nothing to share.
public class GuidIdGenerator : IIdGenerator
{
    public Guid NewId()
    {
        return Guid.NewGuid();
    }
}
