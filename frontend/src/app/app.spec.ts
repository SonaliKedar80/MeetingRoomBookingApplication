import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { App } from './app';
import { Booking, Room } from './booking-api.service';
import { todayUtc } from './utc';

const ROOMS: Room[] = [
  { id: 1, name: 'Boardroom', capacity: 12 },
  { id: 2, name: 'Focus Room', capacity: 4 },
  { id: 3, name: 'Collaboration Hub', capacity: 8 },
];

const SELECTED_DATE = '2030-01-15';

/**
 * Interaction test: drives the real component through its DOM (date picker, form fields, buttons)
 * while HttpTestingController stands in for the ASP.NET Core API.
 */
describe('App (booking flow)', () => {
  let fixture: ComponentFixture<App>;
  let http: HttpTestingController;
  let page: HTMLElement;

  const settle = async () => {
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
  };
  const el = <T extends HTMLElement>(testId: string) =>
    page.querySelector(`[data-testid="${testId}"]`) as T;
  const type = (testId: string, value: string) => {
    const input = el<HTMLInputElement>(testId);
    input.value = value;
    input.dispatchEvent(new Event('input'));
  };
  const bookingRows = () => Array.from(page.querySelectorAll('[data-testid="booking"]')).map((li) => li.textContent);

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [App],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();

    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(App);
    page = fixture.nativeElement;
    await settle();

    // Initial load: rooms + today's (UTC) bookings.
    http.expectOne('/api/rooms').flush(ROOMS);
    http.expectOne(`/api/bookings?date=${todayUtc()}`).flush([]);
    await settle();
  });

  afterEach(() => http.verify());

  it('labels times as UTC and lists the three rooms', () => {
    expect(page.textContent).toContain('All dates and times are in UTC');
    expect(page.textContent).toContain('Date (UTC)');
    expect(ROOMS.every((r) => el(`room-${r.id}`)?.textContent?.includes(r.name))).toBe(true);
  });

  it('selects a date, books a room, shows the new booking, then shows a 409 conflict message', async () => {
    // 1. User picks a date -> bookings for that UTC day are requested.
    const dateInput = el<HTMLInputElement>('date-input');
    dateInput.value = SELECTED_DATE;
    dateInput.dispatchEvent(new Event('change'));
    await settle();
    http.expectOne(`/api/bookings?date=${SELECTED_DATE}`).flush([]);
    await settle();
    expect(el('room-2').textContent).toContain(`No bookings on ${SELECTED_DATE} (UTC)`);

    // 2. User fills the form and submits.
    const roomSelect = el<HTMLSelectElement>('room-select');
    roomSelect.selectedIndex = 1; // Focus Room
    roomSelect.dispatchEvent(new Event('change'));
    type('name-input', 'Alice');
    type('start-input', '10:00');
    type('end-input', '11:00');
    el<HTMLFormElement>('booking-form').dispatchEvent(new Event('submit'));
    await settle();

    const post = http.expectOne({ method: 'POST', url: '/api/bookings' });
    expect(post.request.body).toEqual({
      roomId: 2,
      userName: 'Alice',
      startTimeUtc: `${SELECTED_DATE}T10:00:00Z`,
      endTimeUtc: `${SELECTED_DATE}T11:00:00Z`,
    });
    const created: Booking = {
      id: 7,
      roomId: 2,
      userName: 'Alice',
      startTimeUtc: `${SELECTED_DATE}T10:00:00Z`,
      endTimeUtc: `${SELECTED_DATE}T11:00:00Z`,
      createdAtUtc: '2030-01-01T00:00:00Z',
    };
    post.flush(created, { status: 201, statusText: 'Created' });
    await settle();

    // 3. The day is reloaded and the new booking appears under the right room.
    http.expectOne(`/api/bookings?date=${SELECTED_DATE}`).flush([created]);
    await settle();
    expect(el('banner').textContent).toContain('Booked Focus Room from 10:00 to 11:00 UTC.');
    expect(bookingRows()).toHaveLength(1);
    expect(el('room-2').textContent).toContain('10:00–11:00 UTC');
    expect(el('room-2').textContent).toContain('Alice');

    // 4. A second, overlapping attempt is rejected by the API with 409 -> friendly error banner.
    type('name-input', 'Bob');
    type('start-input', '10:30');
    type('end-input', '11:30');
    el<HTMLFormElement>('booking-form').dispatchEvent(new Event('submit'));
    await settle();

    http.expectOne({ method: 'POST', url: '/api/bookings' }).flush(
      {
        title: 'Time slot already booked',
        status: 409,
        detail: 'This room is already booked from 10:00 to 11:00 UTC by Alice. Please choose a different time or room.',
      },
      { status: 409, statusText: 'Conflict' },
    );
    await settle();

    const banner = el('banner');
    expect(banner.getAttribute('role')).toBe('alert');
    expect(banner.textContent).toContain('already booked from 10:00 to 11:00 UTC by Alice');
    expect(bookingRows()).toHaveLength(1); // nothing new added, no reload issued
  });

  it('shows validation messages from a 400 response', async () => {
    type('name-input', 'Alice');
    type('start-input', '11:00');
    type('end-input', '10:00');
    el<HTMLFormElement>('booking-form').dispatchEvent(new Event('submit'));
    await settle();

    http.expectOne({ method: 'POST', url: '/api/bookings' }).flush(
      { title: 'The booking request is invalid', status: 400, errors: { endTimeUtc: ['End time must be after start time.'] } },
      { status: 400, statusText: 'Bad Request' },
    );
    await settle();

    expect(el('banner').textContent).toContain('End time must be after start time.');
  });

  it('cancels a booking and reloads the day', async () => {
    const booking: Booking = {
      id: 3,
      roomId: 1,
      userName: 'Carol',
      startTimeUtc: `${todayUtc()}T09:00:00Z`,
      endTimeUtc: `${todayUtc()}T09:30:00Z`,
      createdAtUtc: `${todayUtc()}T08:00:00Z`,
    };
    // Re-load today's bookings with one entry by switching date away and back.
    const dateInput = el<HTMLInputElement>('date-input');
    dateInput.value = todayUtc();
    dateInput.dispatchEvent(new Event('change'));
    await settle();
    http.expectOne(`/api/bookings?date=${todayUtc()}`).flush([booking]);
    await settle();

    (page.querySelector('[aria-label="Cancel booking for Carol"]') as HTMLButtonElement).click();
    await settle();
    http.expectOne({ method: 'DELETE', url: '/api/bookings/3' }).flush(null, { status: 204, statusText: 'No Content' });
    await settle();
    http.expectOne(`/api/bookings?date=${todayUtc()}`).flush([]);
    await settle();

    expect(bookingRows()).toHaveLength(0);
    expect(el('banner').textContent).toContain("Cancelled Carol's booking");
  });
});
