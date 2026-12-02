import { HttpClient, HttpErrorResponse, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';

export interface Room {
  id: number;
  name: string;
  capacity: number;
}

/** All timestamps are ISO-8601 UTC strings, e.g. "2030-01-15T10:00:00Z". */
export interface Booking {
  id: number;
  roomId: number;
  userName: string;
  startTimeUtc: string;
  endTimeUtc: string;
  createdAtUtc: string;
}

export interface CreateBookingRequest {
  roomId: number;
  userName: string;
  startTimeUtc: string;
  endTimeUtc: string;
}

/** RFC 9457 ProblemDetails as returned by the API for 400 / 404 / 409. */
interface ProblemDetails {
  title?: string;
  detail?: string;
  status?: number;
  errors?: Record<string, string[]>;
}

@Injectable({ providedIn: 'root' })
export class BookingApiService {
  private readonly http = inject(HttpClient);

  getRooms(): Observable<Room[]> {
    return this.http.get<Room[]>('/api/rooms');
  }

  /** @param dateUtc UTC calendar day as yyyy-MM-dd */
  getBookings(dateUtc: string): Observable<Booking[]> {
    return this.http.get<Booking[]>('/api/bookings', { params: new HttpParams().set('date', dateUtc) });
  }

  createBooking(request: CreateBookingRequest): Observable<Booking> {
    return this.http.post<Booking>('/api/bookings', request);
  }

  cancelBooking(id: number): Observable<void> {
    return this.http.delete<void>(`/api/bookings/${id}`);
  }
}

/** Turns an API error (ProblemDetails) into one user-friendly sentence. */
export function describeApiError(error: unknown): string {
  if (!(error instanceof HttpErrorResponse)) return 'Something went wrong. Please try again.';
  if (error.status === 0) return 'Cannot reach the booking server. Is the API running?';

  const problem = (error.error ?? {}) as ProblemDetails;
  if (problem.errors) {
    const messages = Object.values(problem.errors).flat();
    if (messages.length) return messages.join(' ');
  }
  return problem.detail ?? problem.title ?? `Request failed (HTTP ${error.status}).`;
}
