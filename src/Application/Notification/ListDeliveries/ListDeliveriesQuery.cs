using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Common.Results;

namespace EdgIQ.MurimiOS.Application.Notification.ListDeliveries;
using NotificationDeliveryStatus = global::EdgIQ.MurimiOS.Domain.NotificationDelivery.NotificationDeliveryStatus;

public sealed record ListDeliveriesQuery(NotificationDeliveryStatus? status, int? limit) : IRequest<UseCaseResult>;
