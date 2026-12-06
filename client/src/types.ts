// Mirrors the server DTOs in server/Celd.Api/Application/Dtos.cs.

export type Role = 'Student' | 'Staff';
export type ReservationStatus = 'Reserved' | 'CheckedOut' | 'Cancelled' | 'Returned' | 'Expired';

export interface PagedResult<T> {
  items: T[];
  page: number;
  pageSize: number;
  totalCount: number;
  totalPages: number;
}

export interface CurrentUser {
  id: string;
  displayName: string;
  role: Role;
}

export interface EquipmentSummary {
  id: string;
  assetCode: string;
  name: string;
  category: string;
  isAvailable: boolean;
}

export interface EquipmentDetail extends EquipmentSummary {
  description: string;
}

export interface Reservation {
  id: string;
  equipmentItemId: string;
  itemName: string;
  assetCode: string;
  studentId: string;
  studentName: string;
  status: ReservationStatus;
  isActive: boolean;
  createdAtUtc: string;
  /** Set while Reserved: after this time the reservation expires (SRS v1.2, BR-RES-010). */
  pickupByUtc: string | null;
}

export interface HistoryEvent {
  eventType: string;
  resultingStatus: ReservationStatus;
  /** Null for automatic changes; actorName is then "System". */
  actorId: string | null;
  actorName: string;
  occurredAtUtc: string;
}

/** The FR-ERR-001 problem shape returned by every API error. */
export interface Problem {
  status: number;
  category: 'Validation' | 'Unauthenticated' | 'Forbidden' | 'NotFound' | 'Conflict' | 'RateLimited' | 'ServerError';
  errorCode: string;
  detail: string;
}
