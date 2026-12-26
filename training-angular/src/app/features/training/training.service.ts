import { Injectable, inject } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { BehaviorSubject, EMPTY, Observable } from 'rxjs';
import { catchError, finalize, tap } from 'rxjs/operators';
import { toSignal } from '@angular/core/rxjs-interop';
import { TrainingListViewModel, TakeTrainingViewModel, TrainingResultViewModel, QuestionAnswerSelection } from '../../core/models/training.models';
import { api } from '../../core/api';

@Injectable({ providedIn: 'root' })
export class TrainingService {
  private readonly http = inject(HttpClient);

  private readonly _trainings$ = new BehaviorSubject<TrainingListViewModel[]>([]);
  private readonly _activeTraining$ = new BehaviorSubject<TakeTrainingViewModel | null>(null);
  private readonly _trainingResult$ = new BehaviorSubject<TrainingResultViewModel | null>(null);
  private readonly _loading$ = new BehaviorSubject<boolean>(false);
  private readonly _error$ = new BehaviorSubject<string | null>(null);

  readonly trainings$ = this._trainings$.asObservable();
  readonly activeTraining$ = this._activeTraining$.asObservable();
  readonly trainingResult$ = this._trainingResult$.asObservable();
  readonly loading$ = this._loading$.asObservable();
  readonly error$ = this._error$.asObservable();

  readonly trainings = toSignal(this._trainings$, { initialValue: [] });
  readonly activeTraining = toSignal(this._activeTraining$, { initialValue: null });
  readonly trainingResult = toSignal(this._trainingResult$, { initialValue: null });
  readonly loading = toSignal(this._loading$, { initialValue: false });
  readonly error = toSignal(this._error$, { initialValue: null });

  loadTrainings(): void {
    this._loading$.next(true);
    this._error$.next(null);
    this.http.get<TrainingListViewModel[]>(api('/api/trainings')).pipe(
      tap(q => this._trainings$.next(q)),
      catchError(() => {
        this._error$.next('Failed to load trainings. Please try again.');
        return EMPTY;
      }),
      finalize(() => this._loading$.next(false))
    ).subscribe();
  }

  startTraining(trainingId: number): Observable<TakeTrainingViewModel> {
    // Drop any prior result before the new attempt POSTs. Without this, a
    // fast back-nav from /result into a different training can briefly flash
    // the previous attempt's grade on the result page if the user bounces
    // back out (the signal is shared across attempts).
    this._trainingResult$.next(null);
    return this.http.post<TakeTrainingViewModel>(api(`/api/trainings/${trainingId}/start`), {}).pipe(
      tap(training => this._activeTraining$.next(training))
    );
  }

  submitTraining(attemptId: number, selections: QuestionAnswerSelection[]): Observable<TrainingResultViewModel> {
    return this.http.post<TrainingResultViewModel>(
      api(`/api/trainings/attempts/${attemptId}/submit`),
      selections
    ).pipe(
      tap(result => {
        this._trainingResult$.next(result);
        this._activeTraining$.next(null);
      })
    );
  }

  getResult(attemptId: number): Observable<TrainingResultViewModel> {
    return this.http.get<TrainingResultViewModel>(api(`/api/trainings/attempts/${attemptId}/result`)).pipe(
      tap(result => this._trainingResult$.next(result))
    );
  }
}
