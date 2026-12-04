using NUnit.Framework;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace PoliNorError.Tests
{
	[TestFixture]
	internal class PolicyDelegateCollectionRegistrarTWithTypedErrorProcessorTests
	{
		[Test]
		public void Should_WithTypedErrorProcessorOf_Action_Handle_Typed_Exception()
		{
			var processorCalled = false;
			ProcessingErrorInfo processingErrorInfo = null;

			var policyCollection = PolicyDelegateCollection<int>.Create()
				.WithSimple()
				.AndDelegate(() => throw new InvalidOperationException("typed"))
				.WithTypedErrorProcessorOf<int, InvalidOperationException>((ex, info) =>
				{
					processorCalled = true;
					processingErrorInfo = info;
				});

			var result = policyCollection.BuildCollectionHandler().Handle();

			Assert.That(processorCalled, Is.True);
			Assert.That(processingErrorInfo, Is.Not.Null);
			Assert.That(result.LastPolicyResult.Errors.FirstOrDefault(), Is.InstanceOf<InvalidOperationException>());
		}

		[Test]
		public void Should_WithTypedErrorProcessorOf_Action_With_CancellationType_Handle_Typed_Exception()
		{
			var processorCalled = false;
			ProcessingErrorInfo processingErrorInfo = null;

			var policyCollection = PolicyDelegateCollection<int>.Create()
				.WithSimple()
				.AndDelegate(() => throw new InvalidOperationException("typed"))
				.WithTypedErrorProcessorOf<int, InvalidOperationException>((ex, info) =>
				{
					processorCalled = true;
					processingErrorInfo = info;
				}, CancellationType.Precancelable);

			var result = policyCollection.BuildCollectionHandler().Handle();

			Assert.That(processorCalled, Is.True);
			Assert.That(processingErrorInfo, Is.Not.Null);
			Assert.That(result.LastPolicyResult.Errors.FirstOrDefault(), Is.InstanceOf<InvalidOperationException>());
		}

		[Test]
		public void Should_WithTypedErrorProcessorOf_Action_With_CancellationToken_Handle_Typed_Exception()
		{
			var processorCalled = false;
			ProcessingErrorInfo processingErrorInfo = null;
			CancellationToken receivedToken = default;

			using (var cts = new CancellationTokenSource())
			{
				var policyCollection = PolicyDelegateCollection<int>.Create()
					.WithSimple()
					.AndDelegate(() => throw new InvalidOperationException("typed"))
					.WithTypedErrorProcessorOf<int, InvalidOperationException>((ex, info, token) =>
					{
						processorCalled = true;
						processingErrorInfo = info;
						receivedToken = token;
					});

				var result = policyCollection.BuildCollectionHandler().Handle(cts.Token);

				Assert.That(processorCalled, Is.True);
				Assert.That(processingErrorInfo, Is.Not.Null);
				Assert.That(receivedToken, Is.EqualTo(cts.Token));
				Assert.That(result.LastPolicyResult.Errors.FirstOrDefault(), Is.InstanceOf<InvalidOperationException>());
			}
		}

		[Test]
		public async Task Should_WithTypedErrorProcessorOf_AsyncFunc_Handle_Typed_Exception()
		{
			var processorCalled = false;
			ProcessingErrorInfo processingErrorInfo = null;

			var policyCollection = PolicyDelegateCollection<int>.Create()
				.WithSimple()
				.AndDelegate(async (_) => { await Task.Delay(1); throw new InvalidOperationException("typed"); })
				.WithTypedErrorProcessorOf<int, InvalidOperationException>(async (ex, info) =>
				{
					await Task.Delay(1);
					processorCalled = true;
					processingErrorInfo = info;
				});

			var result = await policyCollection.BuildCollectionHandler().HandleAsync();

			Assert.That(processorCalled, Is.True);
			Assert.That(processingErrorInfo, Is.Not.Null);
			Assert.That(result.LastPolicyResult.Errors.FirstOrDefault(), Is.InstanceOf<InvalidOperationException>());
		}

		[Test]
		public async Task Should_WithTypedErrorProcessorOf_AsyncFunc_With_CancellationType_Handle_Typed_Exception()
		{
			var processorCalled = false;
			ProcessingErrorInfo processingErrorInfo = null;

			var policyCollection = PolicyDelegateCollection<int>.Create()
				.WithSimple()
				.AndDelegate(async (_) => { await Task.Delay(1); throw new InvalidOperationException("typed"); })
				.WithTypedErrorProcessorOf<int, InvalidOperationException>(async (ex, info) =>
				{
					await Task.Delay(1);
					processorCalled = true;
					processingErrorInfo = info;
				}, CancellationType.Precancelable);

			var result = await policyCollection.BuildCollectionHandler().HandleAsync();

			Assert.That(processorCalled, Is.True);
			Assert.That(processingErrorInfo, Is.Not.Null);
			Assert.That(result.LastPolicyResult.Errors.FirstOrDefault(), Is.InstanceOf<InvalidOperationException>());
		}

		[Test]
		public async Task Should_WithTypedErrorProcessorOf_AsyncFunc_With_CancellationToken_Handle_Typed_Exception()
		{
			var processorCalled = false;
			ProcessingErrorInfo processingErrorInfo = null;
			CancellationToken receivedToken = default;

			using (var cts = new CancellationTokenSource())
			{
				var policyCollection = PolicyDelegateCollection<int>.Create()
					.WithSimple()
					.AndDelegate(async (_) => { await Task.Delay(1); throw new InvalidOperationException("typed"); })
					.WithTypedErrorProcessorOf<int, InvalidOperationException>(async (ex, info, token) =>
					{
						await Task.Delay(1);
						processorCalled = true;
						processingErrorInfo = info;
						receivedToken = token;
					});

				var result = await policyCollection.BuildCollectionHandler().HandleAsync(token: cts.Token);

				Assert.That(processorCalled, Is.True);
				Assert.That(processingErrorInfo, Is.Not.Null);
				Assert.That(receivedToken, Is.EqualTo(cts.Token));
				Assert.That(result.LastPolicyResult.Errors.FirstOrDefault(), Is.InstanceOf<InvalidOperationException>());
			}
		}

		[Test]
		public void Should_WithTypedErrorProcessor_Handle_Typed_Exception()
		{
			var processorCalled = false;
			ProcessingErrorInfo processingErrorInfo = null;

			var errorProcessor = new DefaultTypedErrorProcessor<InvalidOperationException>((ex, info) =>
			{
				processorCalled = true;
				processingErrorInfo = info;
			});

			var policyCollection = PolicyDelegateCollection<int>.Create()
				.WithSimple()
				.AndDelegate(() => throw new InvalidOperationException("typed"))
				.WithTypedErrorProcessor<int, InvalidOperationException>(errorProcessor);

			var result = policyCollection.BuildCollectionHandler().Handle();

			Assert.That(processorCalled, Is.True);
			Assert.That(processingErrorInfo, Is.Not.Null);
			Assert.That(result.LastPolicyResult.Errors.FirstOrDefault(), Is.InstanceOf<InvalidOperationException>());
		}

		[Test]
		public void Should_WithTypedErrorProcessorOf_Not_Handle_NonMatching_Exception()
		{
			var processorCalled = false;

			var policyCollection = PolicyDelegateCollection<int>.Create()
				.WithSimple()
				.AndDelegate(() => throw new ArgumentException("wrong type"))
				.WithTypedErrorProcessorOf<int, InvalidOperationException>((ex, info) => processorCalled = true);

			var result = policyCollection.BuildCollectionHandler().Handle();

			Assert.That(processorCalled, Is.False);
			Assert.That(result.LastPolicyResult.Errors.FirstOrDefault(), Is.InstanceOf<ArgumentException>());
		}

		[Test]
		public void Should_WithTypedErrorProcessorOf_Pass_Exception_Message()
		{
			var exceptionMessage = string.Empty;
			ProcessingErrorInfo processingErrorInfo = null;

			var policyCollection = PolicyDelegateCollection<int>.Create()
				.WithSimple()
				.AndDelegate(() => throw new InvalidOperationException("expected message"))
				.WithTypedErrorProcessorOf<int, InvalidOperationException>((ex, info) =>
				{
					exceptionMessage = ex.Message;
					processingErrorInfo = info;
				});

			policyCollection.BuildCollectionHandler().Handle();

			Assert.That(exceptionMessage, Is.EqualTo("expected message"));
			Assert.That(processingErrorInfo, Is.Not.Null);
		}

		[Test]
		public void Should_WithTypedErrorProcessorOf_Handle_Typed_Exception_For_Multiple_Policies()
		{
			var processorCallCount = 0;

			var policyCollection = PolicyDelegateCollection<int>.Create();
			policyCollection.WithSimple().AndDelegate(() => 0).SetPolicyResultFailedIf(_ => true);
			policyCollection.WithSimple().AndDelegate(() => throw new InvalidOperationException("typed"));
			policyCollection.WithTypedErrorProcessorOf<int, InvalidOperationException>((ex, info) => processorCallCount++);

			var result = policyCollection.BuildCollectionHandler().Handle();

			Assert.That(processorCallCount, Is.EqualTo(1));
			Assert.That(result.PolicyDelegateResults.Count(), Is.EqualTo(2));
		}

		[Test]
		public void Should_WithTypedErrorProcessorOf_On_Empty_Collection_Not_Throw()
		{
			var policyCollection = PolicyDelegateCollection<int>.Create();

			Assert.That(() => policyCollection.WithTypedErrorProcessorOf<int, InvalidOperationException>((ex, info) => { }), Throws.Nothing);
		}
	}
}
