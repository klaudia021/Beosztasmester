import {
  HttpBackend,
  HttpClient,
  HttpErrorResponse,
  HttpEvent,
  HttpInterceptorFn,
  HttpResponse,
} from '@angular/common/http';
import { inject } from '@angular/core';
import { catchError, concatMap, map, of, throwError } from 'rxjs';

interface FrontendTrafficLogEntry {
  timestamp: string;
  method: string;
  url: string;
  query: Record<string, string[]>;
  requestBody: unknown;
  responseStatus: number | null;
  responseBody: unknown;
  error: string | null;
}

const trafficLogUrl = '/api/traffic-logs/frontend';

export const trafficLogInterceptor: HttpInterceptorFn = (request, next) => {
  const parsedUrl = new URL(request.urlWithParams, 'http://localhost');
  if (
    (parsedUrl.pathname !== '/api' && !parsedUrl.pathname.startsWith('/api/')) ||
    parsedUrl.pathname === trafficLogUrl
  ) {
    return next(request);
  }

  const loggingClient = new HttpClient(inject(HttpBackend));
  const query: Record<string, string[]> = {};
  parsedUrl.searchParams.forEach((value, key) => {
    (query[key] ??= []).push(value);
  });

  const timestamp = new Date().toISOString();
  const log = (
    responseStatus: number | null,
    responseBody: unknown,
    error: string | null,
  ) => {
    const entry: FrontendTrafficLogEntry = {
      timestamp,
      method: request.method,
      url: request.urlWithParams,
      query,
      requestBody: request.body ?? null,
      responseStatus,
      responseBody: responseBody ?? null,
      error,
    };

    return loggingClient.post<void>(trafficLogUrl, entry).pipe(
      catchError(loggingError => {
        console.error('Failed to write front-end traffic log.', loggingError);
        return of(undefined);
      }),
    );
  };

  return next(request).pipe(
    concatMap((event: HttpEvent<unknown>) => {
      if (!(event instanceof HttpResponse)) {
        return of(event);
      }

      return log(event.status, event.body, null).pipe(map(() => event));
    }),
    catchError((requestError: unknown) => {
      const httpError = requestError instanceof HttpErrorResponse ? requestError : null;
      const errorMessage =
        requestError instanceof Error ? requestError.message : String(requestError);

      return log(
        httpError?.status ?? null,
        httpError?.error ?? null,
        errorMessage,
      ).pipe(concatMap(() => throwError(() => requestError)));
    }),
  );
};
