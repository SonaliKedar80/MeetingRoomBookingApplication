import { Component, computed, inject, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { firstValueFrom } from 'rxjs';
import { Booking, BookingApiService, Room, describeApiError } from './booking-api.service';
import { formatUtcTime, todayUtc, toUtcIso } from './utc';

type Banner = { kind: 'error' | 'success'; message: string };

@Component({
  selector: 'app-root',
  imports: [ReactiveFormsModule],
  templateUrl: './app.html',
  styleUrl: './app.css',
})
export class App {
  private readonly api = inject(BookingApiService);

  protected readonly rooms = signal<Room[]>([]);
  protected readonly bookings = signal<Booking[]>([]);
  protected readonly selectedDate = signal(todayUtc());
  protected readonly loading = signal(false);
  protected readonly saving = signal(false);
  protected readonly banner = signal<Banner | null>(null);

  protected readonly roomsWithBookings = computed(() =>
    this.rooms().map((room) => ({
      room,
      bookings: this.bookings().filter((b) => b.roomId === room.id),
    })),
  );

  protected readonly form = inject(FormBuilder).nonNullable.group({
    roomId: [0, [Validators.required, Validators.min(1)]],
    userName: ['', [Validators.required, Validators.maxLength(100)]],
    startTime: ['09:00', Validators.required],
    endTime: ['10:00', Validators.required],
  });

  protected readonly formatTime = formatUtcTime;

  constructor() {
    void this.loadRooms();
    void this.loadBookings();
  }

  protected onDateChange(value: string): void {
    if (!value) return;
    this.selectedDate.set(value);
    this.banner.set(null);
    void this.loadBookings();
  }

  protected async submit(): Promise<void> {
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      this.banner.set({ kind: 'error', message: 'Please choose a room, enter your name and pick a start and end time.' });
      return;
    }

    const { roomId, userName, startTime, endTime } = this.form.getRawValue();
    const date = this.selectedDate();
    this.saving.set(true);
    this.banner.set(null);
    try {
      const created = await firstValueFrom(
        this.api.createBooking({
          roomId: Number(roomId),
          userName: userName.trim(),
          startTimeUtc: toUtcIso(date, startTime),
          endTimeUtc: toUtcIso(date, endTime),
        }),
      );
      const roomName = this.rooms().find((r) => r.id === created.roomId)?.name ?? 'the room';
      this.banner.set({
        kind: 'success',
        message: `Booked ${roomName} from ${formatUtcTime(created.startTimeUtc)} to ${formatUtcTime(created.endTimeUtc)} UTC.`,
      });
      this.form.controls.userName.reset('');
      await this.loadBookings();
    } catch (error) {
      this.banner.set({ kind: 'error', message: describeApiError(error) });
    } finally {
      this.saving.set(false);
    }
  }

  protected async cancel(booking: Booking): Promise<void> {
    this.banner.set(null);
    try {
      await firstValueFrom(this.api.cancelBooking(booking.id));
      this.banner.set({
        kind: 'success',
        message: `Cancelled ${booking.userName}'s booking (${formatUtcTime(booking.startTimeUtc)}–${formatUtcTime(booking.endTimeUtc)} UTC).`,
      });
      await this.loadBookings();
    } catch (error) {
      this.banner.set({ kind: 'error', message: describeApiError(error) });
    }
  }

  private async loadRooms(): Promise<void> {
    try {
      const rooms = await firstValueFrom(this.api.getRooms());
      this.rooms.set(rooms);
      if (rooms.length && !this.form.controls.roomId.value) this.form.controls.roomId.setValue(rooms[0].id);
    } catch (error) {
      this.banner.set({ kind: 'error', message: describeApiError(error) });
    }
  }

  private async loadBookings(): Promise<void> {
    const date = this.selectedDate();
    this.loading.set(true);
    try {
      const bookings = await firstValueFrom(this.api.getBookings(date));
      // Ignore a late response for a date the user has already navigated away from.
      if (date === this.selectedDate()) this.bookings.set(bookings);
    } catch (error) {
      this.banner.set({ kind: 'error', message: describeApiError(error) });
    } finally {
      this.loading.set(false);
    }
  }
}
