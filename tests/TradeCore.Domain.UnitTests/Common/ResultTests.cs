using Shouldly;
using TradeCore.Domain.Common;
using Xunit;

namespace TradeCore.Domain.UnitTests.Common;

public sealed class ResultTests
{
    [Fact]
    public void Success_ShouldHaveExpectedState()
    {
        var result = Result.Success();

        result.IsSuccess.ShouldBeTrue();
        result.IsFailure.ShouldBeFalse();
        result.Error.ShouldBe(Error.None);
    }

    [Fact]
    public void Failure_ShouldHaveExpectedState()
    {
        var error = Error.BusinessRule("order.insufficient_funds", "Insufficient available balance.");

        var result = Result.Failure(error);

        result.IsSuccess.ShouldBeFalse();
        result.IsFailure.ShouldBeTrue();
        result.Error.ShouldBe(error);
    }

    [Fact]
    public void GenericSuccess_ShouldReturnValue()
    {
        var result = Result.Success(100_000m);

        result.IsSuccess.ShouldBeTrue();
        result.Value.ShouldBe(100_000m);
    }

    [Fact]
    public void GenericFailure_ShouldThrowWhenAccessingValue()
    {
        var error = Error.NotFound("order.not_found", "Order was not found.");
        Result<decimal> result = error;

        result.IsFailure.ShouldBeTrue();
        result.Error.ShouldBe(error);
        Should.Throw<InvalidOperationException>(() => _ = result.Value);
    }

    [Theory]
    [InlineData(ErrorType.Validation)]
    [InlineData(ErrorType.NotFound)]
    [InlineData(ErrorType.Conflict)]
    [InlineData(ErrorType.Unauthorized)]
    [InlineData(ErrorType.Forbidden)]
    [InlineData(ErrorType.BusinessRule)]
    [InlineData(ErrorType.ServiceUnavailable)]
    [InlineData(ErrorType.Failure)]
    public void ErrorFactories_ShouldProduceExpectedErrorType(ErrorType expectedType)
    {
        var error = expectedType switch
        {
            ErrorType.Validation => Error.Validation("code", "msg"),
            ErrorType.NotFound => Error.NotFound("code", "msg"),
            ErrorType.Conflict => Error.Conflict("code", "msg"),
            ErrorType.Unauthorized => Error.Unauthorized("code", "msg"),
            ErrorType.Forbidden => Error.Forbidden("code", "msg"),
            ErrorType.BusinessRule => Error.BusinessRule("code", "msg"),
            ErrorType.ServiceUnavailable => Error.ServiceUnavailable("code", "msg"),
            ErrorType.Failure => Error.Failure("code", "msg"),
            _ => throw new ArgumentOutOfRangeException(nameof(expectedType))
        };

        error.Type.ShouldBe(expectedType);
        error.Code.ShouldBe("code");
        error.Message.ShouldBe("msg");
    }

    [Fact]
    public void Entity_ShouldGenerateVersion7GuidAndCompareByIdAndType()
    {
        var first = new TestEntity();
        var sameId = new TestEntity(first.Id);
        var differentId = new TestEntity();
        var differentType = new OtherTestEntity(first.Id);

        first.Id.ShouldNotBe(Guid.Empty);
        first.Id.Version.ShouldBe(7);

        first.Equals(sameId).ShouldBeTrue();
        (first == sameId).ShouldBeTrue();
        (first != differentId).ShouldBeTrue();
        first.Equals(differentType).ShouldBeFalse();
        first.GetHashCode().ShouldBe(sameId.GetHashCode());
    }

    [Fact]
    public void Entity_ShouldRejectEmptyId()
    {
        Should.Throw<ArgumentException>(() => new TestEntity(Guid.Empty));
    }

    [Fact]
    public void AggregateRoot_ShouldRecordAndClearDomainEvents()
    {
        var aggregate = new TestAggregate();
        var domainEvent = new TestDomainEvent(Guid.CreateVersion7(), DateTimeOffset.UtcNow);

        aggregate.Trigger(domainEvent);
        aggregate.DomainEvents.Count.ShouldBe(1);
        aggregate.DomainEvents.ShouldContain(domainEvent);

        aggregate.ClearDomainEvents();
        aggregate.DomainEvents.ShouldBeEmpty();
    }

    private sealed class TestEntity : Entity
    {
        public TestEntity()
        {
        }

        public TestEntity(Guid id) : base(id)
        {
        }
    }

    private sealed class OtherTestEntity : Entity
    {
        public OtherTestEntity(Guid id) : base(id)
        {
        }
    }

    private sealed class TestAggregate : AggregateRoot
    {
        public void Trigger(IDomainEvent domainEvent) => RaiseDomainEvent(domainEvent);
    }

    private sealed record TestDomainEvent(Guid EventId, DateTimeOffset OccurredAt) : IDomainEvent;
}
